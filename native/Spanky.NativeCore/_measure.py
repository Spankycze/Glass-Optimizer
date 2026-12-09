import re, sys
from _split_tool import items, item_name

for path in sys.argv[1:]:
    lines = open(path, encoding='utf-8', newline='').read().split('\n')
    found = items(lines)
    print(f'== {path} ({len(lines)} lines, header {found[0][0]})')
    for start, end, definition in found:
        name = item_name(lines[definition].strip())
        print(f'  {start + 1:5}..{end:5}  {end - start:4}  {name}')
