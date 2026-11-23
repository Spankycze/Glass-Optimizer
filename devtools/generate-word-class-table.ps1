$ErrorActionPreference = "Stop"
Set-Location (Split-Path -Parent $PSScriptRoot)
# The oracle is the boundary itself, not `\w`: append a unit the boundary always
# counts as non-word and ask whether a boundary precedes it.
$re = [regex]'\b='
$out = New-Object System.Collections.Generic.List[string]
$out.Add('//! Every UTF-16 code unit that a word boundary counts as a word character.')
$out.Add('//!')
$out.Add('//! Generated from the running runtime by asking `[regex]\b=` about each of the 65 536')
$out.Add('//! code units, because that question is the contract the boundary uses: it holds')
$out.Add('//! exactly where the word-ness of the unit before differs from the word-ness of the')
$out.Add('//! unit after. That predicate is not the `[regex]\w` class - it counts U+200C and')
$out.Add('//! U+200D as word units while `\w` does not, and those two are the only differences')
$out.Add('//! across the whole BMP. A lone surrogate half is category Cs, so it is not a word')
$out.Add('//! unit - which is also how `Regex` reads a surrogate pair, one unit at a time.')
$out.Add('//!')
$out.Add('//! Bit i of byte (unit / 8) holds the answer for that unit.')
$out.Add('')
$out.Add('#[rustfmt::skip]')
$out.Add('pub(crate) static WORD_UNITS: [u8; 8_192] = [')
for ($base = 0; $base -lt 65536; $base += 256) {
  $all = New-Object 'byte[]' 32
  for ($b = 0; $b -lt 32; $b++) {
    $v = 0
    for ($i = 0; $i -lt 8; $i++) {
      $unit = [string][char]($base + $b * 8 + $i)
      if ($re.IsMatch($unit + '=')) { $v = $v -bor (1 -shl $i) }
    }
    $all[$b] = $v
  }
  $out.Add('    ' + (($all | ForEach-Object { '0x{0:x2}' -f $_ }) -join ', ') + ',')
}
$out.Add('];')
$path = Join-Path (Get-Location) 'native/Spanky.NativeCore/src/word_class_table.rs'
[System.IO.File]::WriteAllText($path, (($out -join "`n") + "`n"), (New-Object System.Text.UTF8Encoding($false)))
"GENERATED=$path size=$((Get-Item $path).Length) lines=$($out.Count)"
