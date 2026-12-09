import re
import sys

DECL = re.compile(r'^    (?:public|private|internal|protected)\s')
ATTRIBUTED = re.compile(r'^    \[[^\]]*\]\s+(?:public|private|internal|protected)\s')


def is_declaration(line):
    return bool(DECL.match(line) or ATTRIBUTED.match(line))


def member_end(lines, index, end):
    line = lines[index]
    if line.rstrip().endswith(';'):
        return index
    if '=>' in line and not line.rstrip().endswith(';'):
        cursor = index
        while cursor + 1 < end:
            cursor += 1
            if lines[cursor].rstrip().endswith(';'):
                return cursor
        return end - 1
    opens = line.count('(')
    closes = line.count(')')
    if opens > closes and '{' not in line and ' extern ' in line:
        depth = opens - closes
        cursor = index
        while cursor + 1 < end and depth > 0:
            cursor += 1
            depth += lines[cursor].count('(') - lines[cursor].count(')')
        return cursor
    body = '{' in line
    raw = line.count('"""') % 2 == 1
    cursor = index
    while cursor + 1 < end:
        cursor += 1
        current = lines[cursor]
        if current.count('"""') % 2 == 1:
            raw = not raw
            continue
        if raw:
            continue
        if body:
            if current == '    }':
                return cursor
        else:
            if current == '    {':
                body = True
            elif current == '    }':
                return cursor
            elif current.startswith('    ') and not current.startswith('     ') \
                    and current.rstrip().endswith(';'):
                return cursor
    return end - 1


def class_span(lines, marker):
    open_line = next(i for i, line in enumerate(lines) if marker in line)
    close = max(i for i, line in enumerate(lines) if line == '}')
    return open_line, close


def member_spans(lines, start, end):
    found = []
    index = start
    while index < end:
        if not is_declaration(lines[index]):
            index += 1
            continue
        begin = index
        while begin > start:
            previous = lines[begin - 1]
            if previous.startswith('    [') or previous.startswith('    //'):
                begin -= 1
            else:
                break
        stop = member_end(lines, index, end)
        found.append((begin, stop))
        index = stop + 1
    return found


def read(path):
    raw = open(path, encoding='utf-8-sig', newline='').read()
    eol = '\r\n' if '\r\n' in raw else '\n'
    return raw.replace('\r\n', '\n').split('\n'), eol


def write(path, lines, eol):
    open(path, 'w', encoding='utf-8-sig', newline='').write('\n'.join(lines).replace('\n', eol))


def split(name, plan, keep, usings):
    path = name
    lines, eol = read(path)
    open_line, close = class_span(lines, 'partial class RustNativeCore')
    spans = member_spans(lines, open_line + 2, close)
    blocks = {number: lines[begin:stop + 1] for number, (begin, stop) in enumerate(spans)}

    planned = set()
    for indices in plan.values():
        assert not planned & indices, 'overlap'
        planned |= indices
    assert planned | set(keep) == set(blocks), f'plan mismatch: {len(spans)} members'
    assert not planned & set(keep), 'keep overlap'

    stem = path[:-3]
    for suffix, indices in plan.items():
        body = []
        for number in sorted(indices):
            if body:
                body.append('')
            body.extend(blocks[number])
        head = list(usings) + ['', 'namespace SpankyhoOptimizer.Services;', '',
                               'public static partial class RustNativeCore', '{', '']
        write(f'{stem}.{suffix}.cs', head + body + ['}', ''], eol)

    kept = []
    for number in sorted(keep):
        if kept:
            kept.append('')
        kept.extend(blocks[number])
    write(path, lines[:open_line + 2] + [''] + kept + ['}', ''], eol)
    print(name.rsplit('/', 1)[1], 'split:', {suffix: len(i) for suffix, i in plan.items()})


if __name__ == '__main__':
    if sys.argv[1] == 'measure':
        path = sys.argv[2]
        lines, _ = read(path)
        open_line, close = class_span(lines, 'partial class RustNativeCore')
        spans = member_spans(lines, open_line + 2, close)
        covered = set()
        for begin, stop in spans:
            covered.update(range(begin, stop + 1))
        missing = [i + 1 for i in range(open_line + 2, close)
                   if i not in covered and lines[i].strip()]
        for number, (begin, stop) in enumerate(spans):
            declaration = next(i for i in range(begin, stop + 1) if is_declaration(lines[i]))
            print(f'{number:3} {begin + 1:4}..{stop + 1:4} {stop - begin + 1:4}  '
                  f'{lines[declaration].strip()[:92]}')
        print('uncovered:', missing)
