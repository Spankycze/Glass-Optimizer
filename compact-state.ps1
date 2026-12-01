$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$ai=Join-Path $root '.ai-state'
New-Item $ai -ItemType Directory -Force | Out-Null
$state=Join-Path $root 'STATE.md'
$resume=Join-Path $ai 'RESUME.md'
if(-not(Test-Path -LiteralPath $state)){throw 'STATE.md is the only active status document since 17.173.0.'}
$s=Get-Content -Raw -LiteralPath $state
$live=if(Test-Path -LiteralPath $resume){(Get-Content -Raw -LiteralPath $resume).Trim()}else{'Run resume-state.ps1 -Action save to refresh the work snapshot.'}
$head=(($s -split "`n") | Select-Object -First 60) -join "`n"
$out=@(
'# CURRENT_STATE - compact',
'',
'## Current work',
$live,
'',
'## State document head',
$head.Trim(),
'',
'## Rules',
'- The nine older status files were consolidated into STATE.md; do not recreate them.',
'- Read only the relevant STATE.md section for more detail.'
) -join [Environment]::NewLine
Set-Content -LiteralPath (Join-Path $ai 'CURRENT_STATE.md') -Value $out -Encoding utf8
Write-Host 'CURRENT_STATE_OK'
