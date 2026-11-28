param([switch]$Debug)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $root 'dev-perf-env.ps1')
if($env:SPANKY_SCCACHE){$env:RUSTC_WRAPPER=$env:SPANKY_SCCACHE}
$crate=Join-Path $root 'native\Spanky.RuntimeHost'
$manifest=Join-Path $crate 'Cargo.toml'
$mode=if($Debug){'debug'}else{'release'}
$cargo=Join-Path $env:USERPROFILE '.cargo\bin\cargo.exe'
if(-not(Test-Path $cargo)){throw 'Rust cargo not found. Install rustup first.'}
$vswhere='C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
$vs=& $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if([string]::IsNullOrWhiteSpace($vs)){throw 'MSVC x64 toolchain not found.'}
$devcmd=Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
$profileArg=if($Debug){''}else{' --release'}
$cmd='call "'+$devcmd+'" -arch=x64 -host_arch=x64 >nul && "'+$cargo+'" build --locked --bin SpankyhoOptimizer_RuntimeHost --manifest-path "'+$manifest+'"'+$profileArg
$sw=[Diagnostics.Stopwatch]::StartNew()
& "$env:SystemRoot\System32\cmd.exe" /d /s /c $cmd
if($LASTEXITCODE -ne 0){throw "Rust RuntimeHost build failed: $LASTEXITCODE"}
$targetDir=Join-Path $crate ('target\'+$mode)
$source=Join-Path $targetDir 'SpankyhoOptimizer_RuntimeHost.exe'
$destination=Join-Path $targetDir 'SpankyhoOptimizer.RuntimeHost.exe'
if(-not(Test-Path $source)){throw 'Rust RuntimeHost executable was not produced.'}
Copy-Item $source $destination -Force
$sw.Stop()
$hash=(Get-FileHash $destination -Algorithm SHA256).Hash
$global:LASTEXITCODE=0
Write-Host ('RUNTIME_HOST_BUILD_OK {0:n2}s size={1}KB sha256={2} path={3}' -f $sw.Elapsed.TotalSeconds,[math]::Round((Get-Item $destination).Length/1KB,1),$hash,$destination)
