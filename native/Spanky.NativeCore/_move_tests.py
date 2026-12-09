p = 'src/repair_diag_rules.rs'
s = open(p, encoding='utf-8', newline='').read()
marker = '#[cfg(test)]\nmod tests {'
start = s.index(marker)
tests = s[start:]
s = s[:start] + '#[cfg(test)]\nmod tests;\n'
open(p, 'w', encoding='utf-8', newline='').write(s)

body = tests[len(marker):].rstrip()
assert body.endswith('}')
body = body[:body.rfind('}')]
dedented = '\n'.join(line[4:] if line.startswith('    ') else line for line in body.split('\n'))
open('src/repair_diag_rules/tests.rs', 'w', encoding='utf-8', newline='').write(
    'use super::*;\n' + dedented.strip('\n') + '\n')
print('tests moved,', dedented.count('#[test]'), 'tests')
