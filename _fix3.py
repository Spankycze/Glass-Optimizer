p='native/Spanky.NativeCore/src/process_snapshot/tests.rs'
s=open(p,encoding='utf-8',newline='').read()
old='let names = b" Chrome.EXE \r\n\tbad\n\nEDGE.exe";'
assert s.count(old)==1, s.count(old)
s=s.replace(old,'let names = b" Chrome.EXE \r\nbad\ttab\n\nEDGE.exe";')
open(p,'w',encoding='utf-8',newline='').write(s)
print([l for l in s.splitlines() if 'let names = b" Chrome' in l])
