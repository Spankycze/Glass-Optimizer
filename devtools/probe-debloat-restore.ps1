$ErrorActionPreference = 'Stop'

# Dávka 140: Debloater umí i opak odebrání. Sonda dokazuje jen to, co se dá
# ověřit bez zásahu do systému:
#   1) chráněný balík se neobnovuje - ochrana rozhoduje dřív než idempotence,
#      jinak by zaregistrovaná kritická součást vrátila tiché „hotovo“;
#   2) už registrovaný balík končí idempotentním ACK bez volání AddPackageAsync,
#      což je jediná větev, která skutečně nic nemění;
#   3) neexistující identita dostane poctivou větu o Store, ne „výsledek není
#      ověřen“ - to by byla falešná nejistota.
# Skutečné znovu-zaregistrování by vyžadovalo nejdřív nějakou aplikaci odebrat,
# což sonda záměrně nedělá; tu větev dokládá až živé odebrání v aplikaci.
#
# Spínej pod pwsh 7: `pwsh -NoProfile -File devtools\probe-debloat-restore.ps1`.
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
# Sonda musí začít u výstupu appky, ne u Core/bin: jen tam leží vedle sebe
# `Spanky.NativeCore.dll`, WinRT projekce `Microsoft.Windows.SDK.NET.dll` i
# `SpankyhoOptimizer.Core.dll`, takže se LoadFrom kontext postará o oba bez
# vlastního resolveru. Z adresářů vyhovuje ten nejnovější - starý Release z
# předchozího vydání ještě novou metodu neobsahuje.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$elevated = ([System.Security.Principal.WindowsPrincipal]::new(
    [System.Security.Principal.WindowsIdentity]::GetCurrent()
)).IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)
$appDirs = @(
    Get-ChildItem -LiteralPath (Join-Path $repoRoot 'src\SpankyhoOptimizer\bin') -Directory -Recurse -Depth 3 -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match 'net11' -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'SpankyhoOptimizer.Core.dll')) -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'Microsoft.Windows.SDK.NET.dll')) -and
            (Test-Path -LiteralPath (Join-Path $_.FullName 'Spanky.NativeCore.dll')) } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -ExpandProperty FullName
)
if ($appDirs.Count -eq 0) { throw 'Nenašel se výstup appky s Core.dll, projekcí a Spanky.NativeCore.dll.' }
$appDir = $appDirs[0]
$dllPath = Join-Path $appDir 'Spanky.NativeCore.dll'
$corePath = Join-Path $appDir 'SpankyhoOptimizer.Core.dll'
"SOURCE appDir=$appDir"

# LoadLibrary podle absolutní cesty, aby facade odpovídala z čerstvého jádra.
$env:PATH = $appDir + ';' + $env:PATH
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

$asm = [System.Reflection.Assembly]::LoadFrom($corePath)
$flags = [System.Reflection.BindingFlags]::Public -bor
    [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static

function Get-Member([string]$typeName, [string]$memberName) {
    $type = $asm.GetType($typeName)
    if (-not $type) { throw "Typ $typeName se v assembly nenašel." }
    $member = $type.GetMethod($memberName, $flags)
    if (-not $member) { throw "Člen $typeName.$memberName se nenašel." }
    return $member
}

$svc = 'SpankyhoOptimizer.Services'
$restore = Get-Member "$svc.WorkerMutationService" 'RestorePackageAsync'
$appsType = "$svc.InstalledAppService"
$isProtected = Get-Member $appsType 'IsProtectedPackageName'
$findPackage = Get-Member $appsType 'FindRegisteredPackage'
$getInstalled = Get-Member $appsType 'GetInstalledAsync'
$isHandled = Get-Member "$svc.WorkerHostService" 'IsHandledAction'
$requiresElevation = Get-Member "$svc.WorkerPrivilegePolicy" 'RequiresElevation'
$version = Get-Member "$svc.RustNativeCore" 'get_Version'
$reqType = $asm.GetType("$svc.DebloatRestoreRequest")
if (-not $reqType) { throw 'DebloatRestoreRequest se v assembly nenašel.' }

function Resolve-Task($task) {
    $task.GetAwaiter().GetResult()
    return $task.Result
}

$swTotal = [System.Diagnostics.Stopwatch]::StartNew()
$installed = Resolve-Task ($getInstalled.Invoke($null, [object[]]@(
    [System.Threading.CancellationToken]::None, $false, $false)))
$installed = @($installed)
$beforeCount = $installed.Count
"SNAPSHOT apps=$beforeCount scanMs=$([Math]::Round($swTotal.Elapsed.TotalMilliseconds, 0))"

$protectedName = $null
$plainName = $null
foreach ($app in $installed) {
    $fullName = $app.PackageFullName
    if ([string]::IsNullOrWhiteSpace($fullName)) { continue }
    if ([bool]$isProtected.Invoke($null, [object[]]@($app.PackageName))) {
        if (-not $protectedName) { $protectedName = $fullName }
    }
    elseif (-not $plainName) { $plainName = $fullName }
    if ($protectedName -and $plainName) { break }
}
if (-not $protectedName) { throw 'Nenašel se žádný chráněný balík - sonda by nic nedokázala.' }
if (-not $plainName) { throw 'Nenašel se žádný registrovaný nechráněný balík.' }

function Invoke-Restore([string]$fullName) {
    $request = [System.Activator]::CreateInstance($reqType, [object[]]@($fullName))
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $task = $restore.Invoke($null, [object[]]@($request, [System.Threading.CancellationToken]::None))
        # Výsledek se musí zapřít, jinak ho PowerShell pošle do roury a funkce
        # pak vrací pole místo verdiktu.
        $null = $task.GetAwaiter().GetResult()
        return @{ Ok = $true; Detail = 'WorkerAck'; Ms = [Math]::Round($sw.Elapsed.TotalMilliseconds, 2) }
    }
    catch {
        # PowerShell z reflexního selhání dělá RuntimeException, takže se musí
        # jít až k původní výjimce, jinak sonda nevidí skutečnou větu.
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        return @{
            Ok = $false
            Detail = $inner.Message
            Ms = [Math]::Round($sw.Elapsed.TotalMilliseconds, 2)
        }
    }
}

$results = [ordered]@{
    protected  = Invoke-Restore $protectedName
    registered = Invoke-Restore $plainName
    absent     = Invoke-Restore 'SpankyProbe.NevytvarenaIdentita_1.0.0.0_neutral__8wekyb3d8bbwe'
}
$after = Resolve-Task ($getInstalled.Invoke($null, [object[]]@(
    [System.Threading.CancellationToken]::None, $true, $false)))
$afterCount = @($after).Count

"RESTORE protected-name=$protectedName"
"RESTORE registered-name=$plainName"
foreach ($key in 'protected', 'registered', 'absent') {
    $r = $results[$key]
    "RESTORE {0,-10} ack={1,-5} ms={2,-7} detail={3}" -f $key, $r.Ok, $r.Ms, $r.Detail
}

# Odvození cesty k manifestu je riziková část obnovení - kořen musí vést na
# skutečný AppxManifest.xml. Dotaz přes všechny uživatele ale vyžaduje elevovaný
# token, proto se měří jen v něm.
if ($elevated) {
    $row = $findPackage.Invoke($null, [object[]]@($plainName, $true, $true))
    $root = [string]$row.InstalledRoot
    $manifestPath = if ([string]::IsNullOrWhiteSpace($root)) { '' } else { Join-Path $root 'AppxManifest.xml' }
    $manifestExists = $manifestPath.Length -gt 0 -and
        (Test-Path -LiteralPath $manifestPath -PathType Leaf)
    "MANIFEST root=$root exists=$manifestExists"
    if (-not $manifestExists) { throw "Kořen balíčku nevede na manifest: $root" }
}
else { "SKIPPED manifest=výčet přes všechny uživatele vyžaduje elevovaný token" }

if ($results['protected'].Ok) { throw 'Chráněný balík nesmí projít obnovou.' }
if (-not $results['registered'].Ok) { throw "Idempotentní obnovení selhalo: $($results['registered'].Detail)" }
"IL elevated=$elevated"

# Strojová dotaz `FindPackage` přes všechny uživatele vyžaduje elevovaný token,
# ať už ho volá worker nebo tato sonda. Pod Medium IL proto třetí větev není
# měřitelná - sonda to musí říct místo aby hlásila chybu v kódu.
if ($elevated) {
    if ($results['absent'].Ok) { throw 'Neexistující identita nesmí vrátit ACK.' }
    if ($results['absent'].Detail -notmatch 'Store') { throw "Chybí poctivá věta o Store: $($results['absent'].Detail)" }
}
else {
    "SKIPPED absent=vyžaduje elevovaný worker; naměřeno: $($results['absent'].Detail)"
}
if ($afterCount -ne $beforeCount) { throw "Sonda změnila počet aplikací: $beforeCount -> $afterCount" }

"VERSION core=0x$('{0:X}' -f [uint32]$version.Invoke($null, $null))"
"DISPATCH debloat-restore handled=$([bool]$isHandled.Invoke($null, [object[]]@('debloat-restore'))) elevated=$([bool]$requiresElevation.Invoke($null, [object[]]@('debloat-restore')))"
if (-not [bool]$isHandled.Invoke($null, [object[]]@('debloat-restore'))) { throw 'Worker host nedispatchuje debloat-restore.' }
if (-not [bool]$requiresElevation.Invoke($null, [object[]]@('debloat-restore'))) { throw 'debloat-restore není privilegovaná akce.' }

"RESTORE_PROBE_OK apps=$beforeCount unchanged elapsedMs=$([Math]::Round($swTotal.Elapsed.TotalMilliseconds, 0))"
