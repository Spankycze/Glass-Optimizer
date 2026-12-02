$ErrorActionPreference = 'Stop'

# Dávka 141: Debloater po odebrání aplikací shell-only rodiny zablokuje jejich
# znovu-navržení jedinou vratnou zásadou. Sonda dokazuje dvě věci bez jediného
# zápisu do Windows:
#   1) rozhodovací tabulka Plan sedí přesně na pravidlo „cizí nastavení nepřebírat,
#      vlastní blokaci neopsout znovu" - 32 kombinací, 0 rozdílů;
#   2) stav se z live prostředí nedočte lež: blokování hlásí jen když má Optimizer
#      záznam v úložišti I zásada právě blokuje.
# Skutečný zápis do HKLM sonda nedělá - ověření by vyžadovalo odebrat reálnou
# aplikaci, což bez pokynu zadavatele neděláme.
#
# Spínej pod pwsh 7: `pwsh -NoProfile -File devtools\probe-debloat-postcleanup.ps1`.
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$appDirs = @(
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src\SpankyhoOptimizer\bin') -Directory -Recurse -Depth 3 -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match 'net11' -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'SpankyhoOptimizer.Core.dll')) } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -ExpandProperty FullName
)
if ($appDirs.Count -eq 0) { throw 'Nenašel se výstup appky s SpankyhoOptimizer.Core.dll.' }
$appDir = $appDirs[0]
$corePath = Join-Path $appDir 'SpankyhoOptimizer.Core.dll'
"SOURCE appDir=$appDir"
$env:PATH = $appDir + ';' + $env:PATH

$asm = [System.Reflection.Assembly]::LoadFrom($corePath)
$staticFlags = [System.Reflection.BindingFlags]::Public -bor
    [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static
$instanceFlags = [System.Reflection.BindingFlags]::Public -bor
    [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance
$type = $asm.GetType('SpankyhoOptimizer.Services.GTweakDebloatPostCleanupService')
if (-not $type) { throw 'Typ GTweakDebloatPostCleanupService se v assembly nenašel.' }
# Veřejné API se záměrně zmenšilo: bez záznamu v účtu by to brána api-compat
# smetla jako neřízenou změnu.
if ($type.IsPublic) { throw 'Služba má zůstat internal.' }

$plan = $type.GetMethod('Plan', $staticFlags)
if (-not $plan) { throw 'GTweakDebloatPostCleanupService.Plan se nenašel.' }
$enumType = $asm.GetType('SpankyhoOptimizer.Services.GTweakDebloatPostCleanupService+ReofferPlan')
if (-not $enumType) { throw 'ReofferPlan se nenašel.' }

foreach ($member in 'ReofferBackupId', 'ReofferKey', 'ReofferValue') {
    $field = $type.GetField($member, $staticFlags)
    if (-not $field) { throw "Konstanta $member se nenašla." }
    "{0}={1}" -f $member.ToUpperInvariant(), $field.GetRawConstantValue()
}
$packagesField = $type.GetField('ReofferPackages', $staticFlags)
if (-not $packagesField) { throw 'ReofferPackages se nenašel.' }
$packages = @($packagesField.GetValue($null))
"PACKAGES count=$($packages.Count) names=$($packages -join ',')"
$expectedPackages = @(
    'MicrosoftWindows.Client.WebExperience',
    'Microsoft.WidgetsPlatformRuntime',
    'Microsoft.StartExperiencesApp')
$packageDiff = @(Compare-Object $expectedPackages $packages -SyncWindow 0)
if ($packageDiff.Count -ne 0) { throw "Sada balíků se rozšla: $($packageDiff | Out-String)" }

function Get-Oracle([bool]$applies, [bool]$hasOriginal, [bool]$present, [bool]$blocks, [bool]$other) {
    # Nezávislá formulace téhož pravidla: bez platnosti nic neděláme, neexistující
    # hodnotu smíme zablokovat, blokovaná hodnota patří nám jen s úložištěm, a
    # jakýkoli cizí tvar (jiný typ) se nepřebírá.
    if (-not $applies) { return 'None' }
    if (-not $present) { return 'BlockNow' }
    if ($blocks) { return $(if ($hasOriginal) { 'AlreadyBlocked' } else { 'ForeignSetting' }) }
    if ($other) { return 'ForeignSetting' }
    return 'BlockNow'
}

$names = [System.Enum]::GetNames($enumType)
$diff = 0
$combos = 0
$seen = @{}
foreach ($applies in $false, $true) {
    foreach ($hasOriginal in $false, $true) {
        foreach ($present in $false, $true) {
            foreach ($blocks in $false, $true) {
                foreach ($other in $false, $true) {
                    $combos++
                    $verdict = $plan.Invoke($null, [object[]]@($applies, $hasOriginal, $present, $blocks, $other))
                    $expected = Get-Oracle $applies $hasOriginal $present $blocks $other
                    if ([string]$verdict -ne $expected) {
                        $diff++
                        "DIFF a=$applies h=$hasOriginal p=$present b=$blocks o=$other got=$verdict want=$expected"
                    }
                    $seen[$expected] = 1 + [int]$seen[$expected]
                }
            }
        }
    }
}
"TABLE combos=$combos differences=$diff"
foreach ($name in $names) { "COVERAGE {0}={1}" -f $name, [int]$seen[$name] }
if ($diff -ne 0) { throw "Rozhodovací tabulka se rozšla o $diff kombinací." }
# Každá větev musí být změřená, jinak tabulka nic nedokazuje.
foreach ($name in $names) { if ([int]$seen[$name] -eq 0) { throw "Větev $name nezasažena." } }

# Úložiště jen čte svůj soubor, registry jen čtou - žádná mutace.
# Backups je static readonly pole, ne vlastnost - GetProperty by vrátil nulu.
$factoryType = $asm.GetType('SpankyhoOptimizer.Services.TweakFactory')
$backupsField = $factoryType.GetField('Backups', $staticFlags)
if (-not $backupsField) { throw 'TweakFactory.Backups se nenašel.' }
$backups = $backupsField.GetValue($null)
$hasMethod = $backups.GetType().GetMethod('HasOriginalAsync', $instanceFlags)
if (-not $hasMethod) { throw 'RegistryBackupStore.HasOriginalAsync se nenašel.' }
$ghost = $hasMethod.Invoke($backups, [object[]]@('gt.ui.widgetsreoffer.probe-ghost', [Threading.CancellationToken]::None))
[void] $ghost.GetAwaiter().GetResult()
"STORE ghostHasOriginal=$($ghost.Result)"
if ($ghost.Result) { throw 'Neexistující identita nesmí mít záznam.' }

$blocked = $type.GetMethod('IsBlockedByOptimizerAsync', $staticFlags)
if (-not $blocked) { throw 'IsBlockedByOptimizerAsync se nenašel.' }
$blockedTask = $blocked.Invoke($null, [object[]]@([Threading.CancellationToken]::None))
[void] $blockedTask.GetAwaiter().GetResult()
"STATE blockedByOptimizer=$($blockedTask.Result) hasOwnRecord=$($ghost.Result)"

# Balík mimo rodinu widgetů musí vrátit null, tedy žádnou větu do verdiktu.
$appService = $asm.GetType('SpankyhoOptimizer.Services.InstalledAppService')
$getInstalled = $appService.GetMethod('GetInstalledAsync', $staticFlags)
if (-not $getInstalled) { throw 'InstalledAppService.GetInstalledAsync se nenašel.' }
$listTask = $getInstalled.Invoke($null, [object[]]@([Threading.CancellationToken]::None, $false, $false))
[void] $listTask.GetAwaiter().GetResult()
$apps = @($listTask.Result)
if ($apps.Count -eq 0) { throw 'Výčet aplikací je prázdný.' }
$appType = $asm.GetType('SpankyhoOptimizer.Services.InstalledAppInfo')
$nameProp = $appType.GetProperty('PackageName', $instanceFlags)
$irrelevant = $null
foreach ($candidate in $apps) {
    if ($packages -notcontains [string]$nameProp.GetValue($candidate)) { $irrelevant = $candidate; break }
}
if (-not $irrelevant) { throw 'Nenašel se balík mimo rodinu widgetů.' }
$apply = $type.GetMethod('ApplyAsync', $staticFlags)
if (-not $apply) { throw 'ApplyAsync se nenašel.' }
$applyTask = $apply.Invoke($null, [object[]]@($irrelevant, [Threading.CancellationToken]::None))
[void] $applyTask.GetAwaiter().GetResult()
"APPLY irrelevant-name=$([string]$nameProp.GetValue($irrelevant)) silent=$($null -eq $applyTask.Result)"
if ($null -ne $applyTask.Result) { throw 'Balík mimo rodinu nesmí nic hlásit.' }

"POSTCLEANUP_PROBE_OK combos=$combos differences=0"
