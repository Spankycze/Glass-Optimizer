# Publishes the Compact installer, README.md and CHANGELOG.md; extra assets require explicit pruning.
# After a verified publish only the newest releases stay on GitHub: stale installers and their
# README/CHANGELOG assets are retired so the public page cannot offer an outdated build.
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$Repository = 'Spankycze/Glass-Optimizer',
    [string]$InstallerPath = '',
    [string]$ChangelogPath = '',
    [string]$ReadmePath = '',
    [switch]$PruneUnexpectedAssets,
    [int]$KeepReleases = 1,
    [switch]$DeleteOldTags
)

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($InstallerPath)) {
    $InstallerPath = Join-Path $root 'artifacts\release\Glass_Optimizer_Setup_Compact.exe'
}
if ([string]::IsNullOrWhiteSpace($ChangelogPath)) {
    $ChangelogPath = Join-Path $root 'CHANGELOG.md'
}
if ([string]::IsNullOrWhiteSpace($ReadmePath)) {
    $ReadmePath = Join-Path $root 'README.md'
}

foreach ($path in @($InstallerPath, $ChangelogPath, $ReadmePath)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "RELEASE_FILE_NOT_FOUND: $path"
    }
}

function Invoke-GhProbe {
    # Gh writes "not found" to stderr, and a native stderr record aborts under Stop.
    param([string[]]$Arguments)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'SilentlyContinue'
    try {
        $output = (& gh @Arguments 2>&1 | Out-String)
        [pscustomobject]@{ Output = $output.Trim(); ExitCode = $LASTEXITCODE }
    }
    finally {
        $ErrorActionPreference = $previous
    }
}
function New-ReleaseNotesFile {
    # GitHub cuts a release body at 125 000 characters, so publish only the changelog
    # block of THIS tag; the complete CHANGELOG.md stays available as a release asset.
    # The newest block is the handoff record of the NEXT unreleased build, so taking
    # it made every public page advertise a version that was never published.
    param([string]$ChangelogPath, [string]$Tag)
    $lines = [IO.File]::ReadAllLines($ChangelogPath)
    $wanted = '## ' + $Tag.TrimStart('v', 'V')
    $starts = @()
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i].StartsWith('## ')) { $starts += $i }
    }
    $pick = 0
    for ($i = 0; $i -lt $starts.Count; $i++) {
        if ($lines[$starts[$i]].TrimEnd() -eq $wanted) { $pick = $i; break }
    }
    $body = if ($starts.Count -eq 0) { "Glass Optimizer $Tag" }
    elseif ($pick + 1 -lt $starts.Count) {
        ($lines[$starts[$pick]..($starts[$pick + 1] - 1)] -join [Environment]::NewLine)
    }
    else { ($lines[$starts[$pick]..($lines.Count - 1)] -join [Environment]::NewLine) }
    if ($body.Length -gt 120000) { $body = $body.Substring(0, 120000) }
    $path = Join-Path ([IO.Path]::GetTempPath()) "spanky-release-notes-$Tag.md"
    [IO.File]::WriteAllText($path, $body, [Text.UTF8Encoding]::new($false))
    return $path
}

function Get-ReleaseVersionKey {
    # Ordered by version, not publish time: an unparsable or stray tag must never
    # outrank the newest real build and get it deleted.
    param([string]$TagName)
    if ($TagName -match '^v?(\d+)\.(\d+)\.(\d+)$') {
        return [version]::new([int]$Matches[1], [int]$Matches[2], [int]$Matches[3])
    }
    return [version]::new(0, 0, 0)
}

if ([IO.Path]::GetFileName($InstallerPath) -cne 'Glass_Optimizer_Setup_Compact.exe') {
    throw 'RELEASE_INSTALLER_NAME_INVALID'
}
if ([IO.Path]::GetFileName($ChangelogPath) -cne 'CHANGELOG.md') {
    throw 'RELEASE_CHANGELOG_NAME_INVALID'
}
if ([IO.Path]::GetFileName($ReadmePath) -cne 'README.md') {
    throw 'RELEASE_README_NAME_INVALID'
}

$releaseJson = (Invoke-GhProbe -Arguments @('release', 'view', $Tag, '--repo', $Repository, '--json', 'assets'))
if ($releaseJson.ExitCode -ne 0) {
    # Create a release only when its Git tag exists; don't turn transient API/auth failures into release mutations.
    $tagProbe = Invoke-GhProbe -Arguments @('api', "repos/$Repository/git/ref/tags/$Tag", '--silent')
    if ($tagProbe.ExitCode -ne 0) {
        throw "RELEASE_LOOKUP_FAILED_OR_TAG_MISSING: $Tag"
    }
    $title = "Glass Optimizer $($Tag.TrimStart('v', 'V'))"
    $notesPath = New-ReleaseNotesFile -ChangelogPath $ChangelogPath -Tag $Tag
    $created = Invoke-GhProbe -Arguments @('release', 'create', $Tag, '--repo', $Repository,
        '--title', $title, '--notes-file', $notesPath)
    if ($created.ExitCode -ne 0) {
        throw "RELEASE_CREATE_FAILED: $Tag :: $($created.Output)"
    }
    $releaseJson = (Invoke-GhProbe -Arguments @('release', 'view', $Tag, '--repo', $Repository, '--json', 'assets'))
    if ($releaseJson.ExitCode -ne 0) {
        throw "RELEASE_NOT_FOUND: $Tag"
    }
}
$release = $releaseJson.Output | ConvertFrom-Json
# Upload replacements first. A failed transfer must not destroy the working release assets.
$uploadedProbe = Invoke-GhProbe -Arguments @('release', 'upload', $Tag, $InstallerPath,
    $ChangelogPath, $ReadmePath, '--repo', $Repository, '--clobber')
if ($uploadedProbe.ExitCode -ne 0) {
    throw "RELEASE_ASSET_UPLOAD_FAILED :: $($uploadedProbe.Output)"
}

$expected = @('Glass_Optimizer_Setup_Compact.exe', 'CHANGELOG.md', 'README.md')
$verifyJson = Invoke-GhProbe -Arguments @('release', 'view', $Tag, '--repo', $Repository, '--json', 'assets')
if ($verifyJson.ExitCode -ne 0) {
    throw "RELEASE_VERIFY_FAILED :: $($verifyJson.Output)"
}
$uploaded = $verifyJson.Output | ConvertFrom-Json
$uploadedNames = @($uploaded.assets | ForEach-Object name)
foreach ($name in $expected) {
    if ($name -notin $uploadedNames) {
        throw "RELEASE_REQUIRED_ASSET_MISSING: $name"
    }
}
if ($PruneUnexpectedAssets) {
    foreach ($asset in @($uploaded.assets | Where-Object { $_.name -notin $expected })) {
        & gh release delete-asset $Tag $asset.name --repo $Repository --yes
        if ($LASTEXITCODE -ne 0) {
            throw "RELEASE_ASSET_DELETE_FAILED: $($asset.name)"
        }
    }
}
$verifyJson = Invoke-GhProbe -Arguments @('release', 'view', $Tag, '--repo', $Repository, '--json', 'assets')
if ($verifyJson.ExitCode -ne 0) {
    throw "RELEASE_VERIFY_FAILED :: $($verifyJson.Output)"
}
$actual = @((($verifyJson.Output | ConvertFrom-Json).assets | ForEach-Object name) | Sort-Object)
$missing = @($expected | Where-Object { $_ -notin $actual })
if ($missing.Count -gt 0) {
    throw "RELEASE_REQUIRED_ASSET_MISSING: $($missing -join ', ')"
}
if ($PruneUnexpectedAssets -and ($actual -join '|') -ne (($expected | Sort-Object) -join '|')) {
    throw "RELEASE_ASSET_SET_INVALID: $($actual -join ', ')"
}

$hash = (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash

$pruned = 0
$pruneFailed = ''
if ($KeepReleases -gt 0) {
    $listJson = Invoke-GhProbe -Arguments @('release', 'list', '--repo', $Repository, '--limit', '200',
        '--json', 'tagName,publishedAt')
    if ($listJson.ExitCode -ne 0) {
        throw "RELEASE_LIST_FAILED :: $($listJson.Output)"
    }
    $all = @($listJson.Output | ConvertFrom-Json |
        Sort-Object @{ Expression = { Get-ReleaseVersionKey -TagName $_.tagName }; Descending = $true },
                    @{ Expression = { $_.publishedAt }; Descending = $true })
    if (@($all | Where-Object { $_.tagName -eq $Tag }).Count -ne 1) {
        throw "RELEASE_TARGET_MISSING_FROM_LIST: $Tag"
    }
    $keepNames = @(@($all | Select-Object -First $KeepReleases | ForEach-Object tagName)) + $Tag
    foreach ($old in @($all | Where-Object { $_.tagName -notin $keepNames })) {
        $deleteArgs = @('release', 'delete', $old.tagName, '--repo', $Repository, '--yes')
        if ($DeleteOldTags) { $deleteArgs += '--cleanup-tag' }
        $deleted = Invoke-GhProbe -Arguments $deleteArgs
        if ($deleted.ExitCode -ne 0) {
            $pruneFailed = "$pruneFailed $($old.tagName)=$($deleted.Output -replace '\s+', ' ')"
            continue
        }
        $pruned++
    }
}

Write-Output "RELEASE_ASSETS_OK tag=$Tag installer=$hash files=$($actual -join ',') kept=$KeepReleases pruned=$pruned"
if ($pruneFailed) {
    throw "RELEASE_PRUNE_FAILED:$pruneFailed"
}
