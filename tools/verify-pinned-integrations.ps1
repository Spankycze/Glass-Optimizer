param([string]$ProjectRoot=(Split-Path $PSScriptRoot -Parent), [switch]$SkipRuntime)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'source-set.ps1')
$spicetify=Get-SpankySourceText (Join-Path $ProjectRoot 'src\SpankyhoOptimizer\Services\SpicetifyService.cs')
$profile=Get-SpankySourceText (Join-Path $ProjectRoot 'src\SpankyhoOptimizer\Services\ChrisTitusIntegrationService.cs')
$app=Get-SpankyAppSource $ProjectRoot
$ui=Get-SpankySourceText (Join-Path $ProjectRoot 'src\SpankyhoOptimizer\MainWindow.PowerShellCenter.cs')
foreach($needle in @('DownloadPinnedMarketplaceInstallerAsync','api.github.com/repos/spicetify/marketplace/commits/main','raw.githubusercontent.com/spicetify/marketplace/','IsValidMarketplaceInstaller(script)','SHA256.HashData(script)','File.WriteAllBytesAsync(source, bytes','-ExecutionPolicy Bypass -File','Directory.Delete(stage, true)')){
    if(!$spicetify.Contains($needle)){throw "Marketplace pinned stage contract missing $needle"}
}
if($spicetify.Contains('Invoke-Expression (Invoke-WebRequest') -or
    $spicetify.Contains('marketplace/main/resources/install.ps1')){
    throw 'Marketplace unpinned remote-code execution introduced'
}
foreach($needle in @('CheckOneUpdateAsync(ProfileOwner','TimeSpan.FromMinutes(2)','TimeSpan.FromMinutes(30)','HasNewCommit','IsGitHubCommit(sha)','new StagedRepository(destination, previous)','profileSnapshot.Commit()','IsCurrentManagedInstallation','archive.Entries.Count > 5000','maxCompressed = 32L * 1024 * 1024','RunStagingTransactionSmoke()','RunOptInProfileAutoUpdateAsync','IsProfileAutoUpdateDue','GetProfileAutoUpdateEnabled','SetProfileAutoUpdateEnabled','GetProfileAutoUpdateStatusLabel','SaveAutoUpdateResult')){
    if(!$profile.Contains($needle)){throw "PowerShell Profile update contract missing $needle"}
}
if(!$app.Contains('--spicetify-pinned-stage-smoke') -or !$app.Contains('--powershell-profile-update-smoke') -or
    !$app.Contains('--powershell-profile-transaction-smoke') -or
    !$app.Contains('--powershell-profile-auto-policy-smoke') -or
    !$app.Contains('RunOptInProfileAutoUpdateAsync(profileUpdate, token)') -or
    !$ui.Contains('auto = QuickButton') -or
    !$ui.Contains('GetProfileAutoUpdateStatusLabel()')){

    throw 'Offline integration regression CLI missing'
}
Write-Output 'PINNED_INTEGRATION_STATIC_GUARD_OK marketplaceCommit=true boundedPayload=true noIEX=true powershellProfileOnly=true rollback=true noRedundantInstall=true optInAutoUpdate=true titusAiCode=false'
if(!$SkipRuntime){
    $exe=Join-Path $ProjectRoot 'src\SpankyhoOptimizer\bin\Release\net11.0-windows10.0.26100.0\win-x64\SpankyhoOptimizer.exe'
    if(!(Test-Path $exe)){throw "Compiled EXE missing: $exe"}
    foreach($arg in @('--spicetify-pinned-stage-smoke','--powershell-profile-update-smoke','--powershell-profile-transaction-smoke','--powershell-profile-auto-policy-smoke')){
        $p=Start-Process -FilePath $exe -ArgumentList $arg -Wait -PassThru
        if($p.ExitCode -ne 0){throw "$arg exit $($p.ExitCode)"}
    }
    Write-Output 'PINNED_INTEGRATION_RUNTIME_GUARD_OK offline=true writes=false'
}
