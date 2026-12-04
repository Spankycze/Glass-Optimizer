param([switch]$Debug,[string]$Version,[string]$OutputDir,[string]$TargetDir)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $root 'dev-perf-env.ps1')
$rustKache=Get-Command kache.exe -CommandType Application -ErrorAction SilentlyContinue|Select-Object -First 1; if($rustKache){$env:RUSTC_WRAPPER=$rustKache.Source}elseif($env:SPANKY_SCCACHE){$env:RUSTC_WRAPPER=$env:SPANKY_SCCACHE}
$crate=Join-Path $root 'native\Spanky.RuntimeHost'
$manifest=Join-Path $crate 'Cargo.toml'
$mode=if($Debug){'debug'}else{'release'}
# The host version has one source (Directory.Build.props). The release gate
# passes it explicitly so Cargo.toml never carries a second copy to maintain.
if([string]::IsNullOrWhiteSpace($Version)){
  $props=Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
  $versionMatch=[regex]::Match($props,'<SpankyVersion>(\d+\.\d+\.\d+)</SpankyVersion>')
  if(-not $versionMatch.Success){throw 'Source version missing from Directory.Build.props.'}
  $Version=$versionMatch.Groups[1].Value
}
$env:SPANKY_VERSION=$Version
# Isolated release builds keep cargo output out of the shared dev target dir
# that a source smoke process may keep loaded; restore the env afterwards
# because this script runs in-process during the release gate.
$setTargetDir=-not [string]::IsNullOrWhiteSpace($TargetDir)
$cargo=Join-Path $env:USERPROFILE '.cargo\bin\cargo.exe'
if(-not(Test-Path $cargo)){throw 'Rust cargo not found. Install rustup first.'}
$vswhere='C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if([string]::IsNullOrWhiteSpace($vs)){throw 'MSVC x64 toolchain not found.'}
$devcmd=Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
$profileArg=if($Debug){''}else{' --release'}
$cmd='call "'+$devcmd+'" -arch=x64 -host_arch=x64 >nul && "'+$cargo+'" build --locked --bin SpankyhoOptimizer_RuntimeHost --manifest-path "'+$manifest+'"'+$profileArg
$sw=[Diagnostics.Stopwatch]::StartNew()
$previousTargetDir=[Environment]::GetEnvironmentVariable('CARGO_TARGET_DIR','Process')
try {
  if($setTargetDir){$env:CARGO_TARGET_DIR=$TargetDir}
  & "$env:SystemRoot\System32\cmd.exe" /d /s /c $cmd
  if($LASTEXITCODE -ne 0){throw "Rust RuntimeHost build failed: $LASTEXITCODE"}
} finally {
  if($setTargetDir){[Environment]::SetEnvironmentVariable('CARGO_TARGET_DIR',$previousTargetDir,'Process')}
}
# Cargo writes to CARGO_TARGET_DIR\<profile> when -TargetDir redirects the
# build; the renamed exe lands in -OutputDir when given, else next to cargo.
$cargoDir=if($setTargetDir){Join-Path $TargetDir $mode}else{Join-Path $crate ('target\'+$mode)}
$source=Join-Path $cargoDir 'SpankyhoOptimizer_RuntimeHost.exe'
$destinationDir=if([string]::IsNullOrWhiteSpace($OutputDir)){$cargoDir}else{$OutputDir}
$destination=Join-Path $destinationDir 'SpankyhoOptimizer.RuntimeHost.exe'
if(-not(Test-Path $source)){throw 'Rust RuntimeHost executable was not produced.'}
New-Item -ItemType Directory -Force -Path $destinationDir | Out-Null
Copy-Item $source $destination -Force
$sw.Stop()
$hash=(Get-FileHash $destination -Algorithm SHA256).Hash
$global:LASTEXITCODE=0
Write-Host ('RUNTIME_HOST_BUILD_OK {0:n2}s size={1}KB version={2} sha256={3} path={4}' -f $sw.Elapsed.TotalSeconds,[math]::Round((Get-Item $destination).Length/1KB,1),$Version,$hash,$destination)
