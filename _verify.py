import re, glob, subprocess

def members(text, decl_startswith):
    lines = text.split('\n')
    decl = next(i for i, line in enumerate(lines) if line.startswith(decl_startswith))
    class_end = max(i for i, line in enumerate(lines) if line == '}')
    return [lines[i].strip() for i in range(decl + 2, class_end)
            if re.match(r'^    (public|private|internal|protected)\b', lines[i])]

for service, pattern in [
    ('InstalledAppService', 'public static partial class InstalledAppService'),
    ('SystemRepairDiagnosticsService', 'public static partial class SystemRepairDiagnosticsService'),
]:
    old = subprocess.run(['git', 'show', f'HEAD:src/SpankyhoOptimizer/Services/{service}.cs'],
                         capture_output=True, check=True).stdout.decode('utf-8-sig')
    before = members(old, 'public static class ' + service)
    now = []
    for path in sorted(glob.glob(f'src/SpankyhoOptimizer/Services/{service}*.cs')):
        now.extend(members(open(path, encoding='utf-8-sig').read(), pattern))
    before_sorted, now_sorted = sorted(before), sorted(now)
    print(service, 'members before', len(before), 'after', len(now),
          'identical' if before_sorted == now_sorted else 'DIFFERENT')
    if before_sorted != now_sorted:
        print(' missing:', [m for m in before_sorted if m not in now_sorted][:5])
        print(' extra  :', [m for m in now_sorted if m not in before_sorted][:5])
