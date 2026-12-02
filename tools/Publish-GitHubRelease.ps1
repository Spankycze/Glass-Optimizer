# Publishes the Compact installer, README.md and CHANGELOG.md; extra assets require explicit pruning.
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$Repository = 'Spankycze/Glass-Optimizer',
    [string]$InstallerPath = '',
    [string]$ChangelogPath = '',
    [string]$ReadmePath = '',
    [switch]$PruneUnexpectedAssets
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
    # GitHub cuts a release body at 125 000 characters, so publish only the newest
    # changelog block; the complete CHANGELOG.md stays available as a release asset.
    param([string]$ChangelogPath, [string]$Tag)
    $lines = [IO.File]::ReadAllLines($ChangelogPath)
    $start = -1
    $stop = $lines.Count
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if (-not $lines[$i].StartsWith('## ')) { continue }
        if ($start -lt 0) { $start = $i } else { $stop = $i; break }
    }
    $body = if ($start -lt 0) { "Glass Optimizer $Tag" }
    else { ($lines[$start..($stop - 1)] -join [Environment]::NewLine) }
    if ($body.Length -gt 120000) { $body = $body.Substring(0, 120000) }
    $path = Join-Path ([IO.Path]::GetTempPath()) "spanky-release-notes-$Tag.md"
    [IO.File]::WriteAllText($path, $body, [Text.UTF8Encoding]::new($false))
    return $path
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
Write-Output "RELEASE_ASSETS_OK tag=$Tag installer=$hash files=$($actual -join ',')"
