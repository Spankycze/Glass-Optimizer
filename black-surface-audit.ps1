$ErrorActionPreference='Stop'
$root=Split-Path -Parent $MyInvocation.MyCommand.Path
$src=Join-Path $root 'src\SpankyhoOptimizer'

function Get-NonGeneratedFiles([string]$baseDir){
  $list=[Collections.Generic.List[string]]::new(800)
  $stack=[Collections.Generic.Stack[string]]::new()
  $stack.Push($baseDir)
  while($stack.Count -gt 0){
    $dir=$stack.Pop()
    foreach($sub in [IO.Directory]::EnumerateDirectories($dir)){
      $name=[IO.Path]::GetFileName($sub)
      if($name.Equals('bin',[StringComparison]::OrdinalIgnoreCase) -or
         $name.Equals('obj',[StringComparison]::OrdinalIgnoreCase)){ continue }
      $stack.Push($sub)
    }
    foreach($f in [IO.Directory]::EnumerateFiles($dir)){
      if($f.EndsWith('.cs',[StringComparison]::OrdinalIgnoreCase) -or
         $f.EndsWith('.xaml',[StringComparison]::OrdinalIgnoreCase)){
        $list.Add($f)
      }
    }
  }
  return $list
}

$files=Get-NonGeneratedFiles $src
$violations=[Collections.Generic.List[string]]::new()

$rxBlack=[regex]::new('Colors\.Black|Brushes\.Black|#(?:FF|DD|CC|AA)000000', [Text.RegularExpressions.RegexOptions]::Compiled -bor [Text.RegularExpressions.RegexOptions]::IgnoreCase)
$rxArgb=[regex]::new('Background\s*=\s*ThemeColor\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)', [Text.RegularExpressions.RegexOptions]::Compiled -bor [Text.RegularExpressions.RegexOptions]::IgnoreCase)
$rxRgb=[regex]::new('Background\s*=\s*ThemeColor\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)', [Text.RegularExpressions.RegexOptions]::Compiled -bor [Text.RegularExpressions.RegexOptions]::IgnoreCase)
$rxOverlay=[regex]::new('overlay\.Background\s*=\s*ThemeColor\(\s*(\d+)', [Text.RegularExpressions.RegexOptions]::Compiled -bor [Text.RegularExpressions.RegexOptions]::IgnoreCase)

foreach($filePath in $files){
  $text=[IO.File]::ReadAllText($filePath)
  if($text.IndexOf('ThemeColor(', [StringComparison]::OrdinalIgnoreCase) -lt 0 -and
     $text.IndexOf('.Black', [StringComparison]::OrdinalIgnoreCase) -lt 0 -and
     $text.IndexOf('000000', [StringComparison]::Ordinal) -lt 0){
    continue
  }
  $lines=$text.Split([char]10)
  for($i=0;$i -lt $lines.Length;$i++){
    $line=$lines[$i]
    if($rxBlack.IsMatch($line)){
      $violations.Add(('{0}:{1}: explicit black token' -f $filePath,($i+1)))
      continue
    }
    $m=$rxArgb.Match($line)
    if($m.Success){
      $a=[int]$m.Groups[1].Value; $r=[int]$m.Groups[2].Value; $g=[int]$m.Groups[3].Value; $b=[int]$m.Groups[4].Value
      if($a -ge 128 -and $r -le 20 -and $g -le 20 -and $b -le 20){
        $violations.Add(('{0}:{1}: opaque near-black Background A={2} RGB={3},{4},{5}' -f $filePath,($i+1),$a,$r,$g,$b))
      }
    }
    $m=$rxRgb.Match($line)
    if($m.Success){
      $r=[int]$m.Groups[1].Value; $g=[int]$m.Groups[2].Value; $b=[int]$m.Groups[3].Value
      if($r -le 20 -and $g -le 20 -and $b -le 20){
        $violations.Add(('{0}:{1}: solid near-black Background RGB={2},{3},{4}' -f $filePath,($i+1),$r,$g,$b))
      }
    }
    $m=$rxOverlay.Match($line)
    if($m.Success){
      $a=[int]$m.Groups[1].Value
      if($a -gt 112){
        $violations.Add(('{0}:{1}: modal overlay alpha too high ({2})' -f $filePath,($i+1),$a))
      }
    }
  }
}
if($violations.Count -gt 0){
  $violations | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  throw ('Black surface audit failed with {0} violation(s).' -f $violations.Count)
}
Write-Host ('BLACK_SURFACE_AUDIT_OK files={0}' -f $files.Count)
