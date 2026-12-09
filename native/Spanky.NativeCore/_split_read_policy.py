import os, re
SRC='src/ai_journal_read_policy.rs'
lines=open(SRC,encoding='utf-8',newline='').read().split('\n')
n=len(lines)

def end_of(start):
    d=0; j=start
    while j<n:
        d+=lines[j].count('{')-lines[j].count('}')
        if d<=0 and (lines[j].rstrip().endswith(';') or lines[j].rstrip().endswith('}')):
            break
        j+=1
    return j+1

def up(start):
    s=start
    while s>0 and re.match(r'\s*(#\[|///|//!)', lines[s-1]):
        s-=1
    return s

top={}
i=0
while i<n:
    m=re.match(r'(pub(?:\([a-z]+\))? )?(unsafe )?(extern "C" )?(fn|struct|enum|type|const|static)\b', lines[i])
    if m and ')' in lines[i] or m:
        name_m=re.search(r'\b(?:fn|struct|enum|type|const|static) (\w+)', lines[i])
        if name_m:
            s=up(i); e=end_of(i)
            top.setdefault(name_m.group(1), []).append((s,e))
            i=e; continue
    i+=1

plan={
 'encoding':['JournalEncoding','BOM_TABLE','detect_journal_encoding','decode_journal_bytes_strict','decode_utf8_strict','decode_utf16_strict','decode_utf32_strict'],
 'ordinal':['ordinal_ignore_case_key','eq_ordinal_ignore_case','cmp_ordinal_ignore_case'],
 'journal':['flag','split_items','spanky_ai_journal_can_reuse_rejected','spanky_ai_journal_decode_strict_utf8'],
 'preset':['spanky_safe_preset_allows_utf8','spanky_safe_preset_validate_exclusions_utf8','spanky_safe_preset_normalize_exclusions_utf8'],
}
missing=[k for v in plan.values() for k in v if k not in top]
assert not missing, missing

tests_start=next(i for i,l in enumerate(lines) if l=='mod tests {')
assert lines[tests_start-1]=='#[cfg(test)]'

os.makedirs('src/ai_journal_read_policy', exist_ok=True)
used=set()
for name, items in plan.items():
    spans=[top[t][0] for t in items]
    spans.sort()
    body='\n\n'.join('\n'.join(lines[s:e]).strip('\n') for s,e in spans)
    open(f'src/ai_journal_read_policy/{name}.rs','w',encoding='utf-8',newline='').write('use super::*;\n\n'+body+'\n')
    for s,e in spans: used.update(range(s,e))
    print(name, body.count('\n')+1)

# tests -> tests.rs (dedent)
end=max(j for j,l in enumerate(lines) if l=='}')
body=lines[tests_start+1:end]
ded=[l[4:] if l.startswith('    ') else l for l in body]
open('src/ai_journal_read_policy/tests.rs','w',encoding='utf-8',newline='').write('\n'.join(ded).strip('\n')+'\n')
print('tests', len(ded))

rest=[l for i,l in enumerate(lines[:tests_start-1]) if i not in used]
out=[]
for l in rest:
    if l=='' and out and out[-1]=='': continue
    out.append(l)
text='\n'.join(out).rstrip('\n')
text+='''

mod encoding;
mod journal;
mod ordinal;
mod preset;

use encoding::*;
use journal::*;
use ordinal::*;
use preset::*;

pub use journal::{spanky_ai_journal_can_reuse_rejected, spanky_ai_journal_decode_strict_utf8};
pub use preset::{
    spanky_safe_preset_allows_utf8, spanky_safe_preset_normalize_exclusions_utf8,
    spanky_safe_preset_validate_exclusions_utf8,
};

#[cfg(test)]
mod tests;
'''
open(SRC,'w',encoding='utf-8',newline='').write(text)
print('parent', text.count('\n')+1)
