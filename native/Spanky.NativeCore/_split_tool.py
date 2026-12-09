import os
import re

TOP_DEF = re.compile(
    r'^(pub(\([^)]*\))?\s+)?(unsafe\s+)?(extern\s+"C"\s+)?(fn|struct|enum|impl|const|static|mod|trait|type)\b'
)


def items(lines):
    starts = []
    for index, line in enumerate(lines):
        if not TOP_DEF.match(line):
            continue
        start = index
        while start > 0:
            prev = lines[start - 1]
            if prev.startswith('///') or prev.startswith('#[') or prev.startswith('//!'):
                start -= 1
            else:
                break
        starts.append((start, index))
    out = []
    for pos, (start, definition) in enumerate(starts):
        end = starts[pos + 1][0] if pos + 1 < len(starts) else len(lines)
        while end > definition + 1 and lines[end - 1].strip() == '':
            end -= 1
        out.append((start, end, definition))
    return out


def item_name(line):
    match = re.search(r'\bfn\s+([A-Za-z0-9_]+)', line)
    if match:
        return match.group(1)
    match = re.search(r'\b(?:struct|enum|type|trait|mod)\s+([A-Za-z0-9_]+)', line)
    if match:
        return match.group(1)
    match = re.search(r'\bimpl\b[^\s]*\s*(?:<[^>]*>)?\s*(?:for\s+)?([A-Za-z0-9_]+)', line)
    if match:
        return 'impl ' + match.group(1)
    match = re.search(r'\b(?:const|static)\s+([A-Za-z0-9_]+)', line)
    if match:
        return match.group(1)
    raise SystemExit('cannot name item: ' + line)


def split(path, groups, parent_header_end, out_dir):
    lines = open(path, encoding='utf-8', newline='').read().split('\n')
    found = items(lines)
    header = lines[:found[0][0]]
    buckets = {name: [] for name in groups if name != 'parent'}
    parent_items = []
    used = set()
    for start, end, definition in found:
        name = item_name(lines[definition])
        target = None
        for group, names in groups.items():
            if name in names:
                target = group
                used.add(name)
                break
        if target is None:
            raise SystemExit(f'{path}: item {name} has no module')
        chunk = '\n'.join(lines[start:end])
        if target == 'parent':
            parent_items.append(chunk)
        else:
            buckets[target].append(chunk)
    declared = {name for names in groups.values() for name in names}
    missing = declared - used
    if missing:
        raise SystemExit(f'{path}: declared but not found: {sorted(missing)}')
    os.makedirs(out_dir, exist_ok=True)
    for group, chunks in buckets.items():
        body = '\n\n'.join(chunk.strip('\n') for chunk in chunks)
        text = 'use super::*;\n\n' + body + '\n'
        open(os.path.join(out_dir, group + '.rs'), 'w', encoding='utf-8', newline='').write(text)
    parent = '\n'.join(header).rstrip('\n') + '\n'
    for chunk in parent_items:
        parent += '\n' + chunk.strip('\n') + '\n'
    children = [group for group in groups if group != 'parent']
    for group in children:
        parent += f'\nmod {group};'
    if children:
        parent += '\n'
    open(path, 'w', encoding='utf-8', newline='').write(parent)
    print(f'{path}: header {len(header)} lines, parent {len(parent_items)} items, '
          + ', '.join(f'{group}={len(chunks)}' for group, chunks in buckets.items()))
