param([int]$BulkFiles = 400)
$ErrorActionPreference = 'Stop'

# Dávka 84: průchod NTFS kompresí bez compact.exe.
#
# Jednotkou parity je konečný stav stromu, ne text výpisu nástroje. Dva
# identické stromy projdou jednou nástrojem a podruhé nativní cestou, položka
# od položky, a stav se čte nad oběma cestami stejným signálem. Řídicí volání
# FSCTL_GET_COMPRESSION vrací z tohoto procesu Error 5 na každé položce (měřeno
# proti samostatné sondě, kde tentýž kód stav vrátí); proto čtejší vrstva
# hlásí, odkud stav zná, a parita se počítá jen z čtení, která mají stejný
# zdroj. Bit FILE_ATTRIBUTE_COMPRESSED je navíc přesně to, co zápis nastavuje
# a co vidí Explorer i `dir /C`, tedy i to, na čem idempotence portu stojí.
#
# Strom záměrně obsahuje chování, která Microsoft nikde nedokumentoval a která
# byla před portem změřena: uzel spojení nástroj ani po /C nezmění a nevstoupí
# do něj; soubor jen pro čtení zůstává po obou cestách ReadOnly; položka od 259
# znaků celé cesty je jediné oznámené odchýlení, kde nástroj skončí a nativní
# cesta pokračuje, protože slib dialogu „rekurzivně“ platí pro ni.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class NtfsCompressionProbe
{
    private const string Dll = @"$dllPath";

    private const uint FSCTL_GET_COMPRESSION = 0x0009C03C;
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_ALL = 0x7;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint COMPRESSED_ATTRIBUTE = 0x800;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_set_ntfs_compression(
        string root, int compress, nint cancel, nint buffer, nuint capacity);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateFileW(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        nint handle, uint ioctl, byte[] input, int inputSize, byte[] output, int outputSize,
        out int returned, nint overlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string path);

    private static string Extended(string path)
    {
        return path.StartsWith(@"\\?\") ? path : @"\\?\" + path;
    }

    /// `state attributes source`. Zdroj 1 je řídicí volání, 0 odvození z bitu.
    public static string Read(string path, bool isDirectory)
    {
        uint attrs = GetFileAttributesW(Extended(path));
        uint flags = isDirectory ? FILE_FLAG_BACKUP_SEMANTICS : 0u;
        nint handle = CreateFileW(
            Extended(path), GENERIC_READ, FILE_SHARE_ALL,
            nint.Zero, OPEN_EXISTING, flags, nint.Zero);
        if (handle != nint.Zero && handle != nint.Zero - 1)
        {
            try
            {
                byte[] buffer = new byte[2];
                int returned;
                if (DeviceIoControl(handle, FSCTL_GET_COMPRESSION, null, 0,
                        buffer, buffer.Length, out returned, nint.Zero) && returned == 2)
                {
                    return (int)(buffer[0] | (buffer[1] << 8)) + "`t" + attrs + "`t1";
                }
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        int derived = (attrs & COMPRESSED_ATTRIBUTE) != 0 ? 2 : 0;
        return derived + "`t" + attrs + "`t0";
    }

    public static string Sweep(string root, bool compress, bool cancelBefore)
    {
        int[] box = new int[1];
        if (cancelBefore) box[0] = 1;
        byte[] row = new byte[256];
        GCHandle pinned = GCHandle.Alloc(box, GCHandleType.Pinned);
        GCHandle rowPinned = GCHandle.Alloc(row, GCHandleType.Pinned);
        try
        {
            nint cancel = cancelBefore ? pinned.AddrOfPinnedObject() : nint.Zero;
            nint written = spanky_set_ntfs_compression(
                root, compress ? 1 : 0, cancel, rowPinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0) return written.ToString();
            return Encoding.UTF8.GetString(row, 0, (int)written).TrimEnd('\n');
        }
        finally
        {
            rowPinned.Free();
            pinned.Free();
        }
    }
}
"@

function Get-TreeState([string]$root) {
    $map = [ordered]@{}
    $stack = [System.Collections.Generic.Stack[string]]::new()
    $stack.Push($root)
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        foreach ($entry in [System.IO.Directory]::GetFileSystemEntries($dir)) {
            $attrs = [System.IO.File]::GetAttributes($entry)
            $isLink = [bool]($attrs -band [IO.FileAttributes]::ReparsePoint)
            $isDir = [bool]($attrs -band [IO.FileAttributes]::Directory)
            $key = $entry.Substring($root.Length).TrimStart('\')
            $map[$key] = [NtfsCompressionProbe]::Read($entry, $isDir)
            if ($isDir -and -not $isLink) { $stack.Push($entry) }
        }
    }
    return $map
}

function State([string]$row) { return ($row -split "`t")[0] }
function Source([string]$row) { return ($row -split "`t")[2] }

function Count-By([System.Collections.IDictionary]$map, [scriptblock]$predicate) {
    $n = 0
    foreach ($row in $map.Values) { if (& $predicate $row) { $n++ } }
    return $n
}

function New-Tree([string]$root, [int]$bulkFiles) {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
    New-Item -ItemType Directory -Path $root | Out-Null
    $blob = [byte[]]::new(240 * 1024)
    for ($i = 0; $i -lt $blob.Length; $i++) { $blob[$i] = [byte](65 + ($i % 26)) }
    $small = [byte[]]::new(4 * 1024)
    for ($i = 0; $i -lt $small.Length; $i++) { $small[$i] = [byte](122 - ($i % 26)) }
    $uni = '{0}ineni-{0}{1}rky.txt' -f [char]0x10D, [char]0xE1
    [IO.File]::WriteAllBytes((Join-Path $root 'plain.txt'), $blob)
    [IO.File]::WriteAllBytes((Join-Path $root 'mid.txt'), $small)
    [IO.File]::WriteAllBytes((Join-Path $root 'zero-byte.txt'), [byte[]]::new(0))
    [IO.File]::WriteAllBytes((Join-Path $root $uni), $small)
    [IO.File]::WriteAllBytes((Join-Path $root 'ro.txt'), $small)
    (Get-Item -LiteralPath (Join-Path $root 'ro.txt')).Attributes = 'ReadOnly, Archive'
    [IO.File]::WriteAllBytes((Join-Path $root 'hidden.txt'), $small)
    (Get-Item -LiteralPath (Join-Path $root 'hidden.txt')).Attributes = 'Hidden, Archive'
    New-Item -ItemType Directory -Path (Join-Path $root 'sub\deep') | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $root 'sub\nested.txt'), $small)
    [IO.File]::WriteAllBytes((Join-Path $root 'sub\deep\deeper.txt'), $small)
    New-Item -ItemType Directory -Path (Join-Path $root 'empty-dir') | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $root 'hidden-dir') | Out-Null
    (Get-Item -LiteralPath (Join-Path $root 'hidden-dir')).Attributes = 'Hidden'
    [IO.File]::WriteAllBytes((Join-Path $root 'hidden-dir\inside.txt'), $small)
    New-Item -ItemType Directory -Path (Join-Path $root 'bulk') | Out-Null
    for ($i = 0; $i -lt $bulkFiles; $i++) {
        [IO.File]::WriteAllBytes((Join-Path $root ('bulk\f{0:d4}.txt' -f $i)), $small)
    }
    $outside = Join-Path $root 'outside'
    New-Item -ItemType Directory -Path $outside | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $outside 'payload.txt'), $blob)
    & cmd.exe /c "mklink /J ""$root\link"" ""$outside""" | Out-Null
    $l70 = 'x' * 70
    $deep = Join-Path $root ($l70 + '\' + $l70 + '\' + $l70)
    New-Item -ItemType Directory -Path $deep -Force | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $deep 'deep.txt'), $small)
}

function Invoke-Tool([string]$root, [bool]$compress) {
    $mode = if ($compress) { '/C' } else { '/U' }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $out = & compact.exe $mode "/S:$root" /I /Q "$root\*" 2>&1
    $sw.Stop()
    return [pscustomobject]@{ Ms = $sw.Elapsed.TotalMilliseconds; Out = ($out -join ' ') }
}

function Split-Row([string]$row) {
    $cells = $row -split "`t"
    if ($cells.Count -ne 6) { return $null }
    return [pscustomobject]@{
        Entries = [long]$cells[0]; Applied = [long]$cells[1]; Already = [long]$cells[2]
        Skipped = [long]$cells[3]; Failed = [long]$cells[4]; LastError = [int]$cells[5]
    }
}

$base = Join-Path $env:LOCALAPPDATA 'Temp\d84-ntfs'
# Obě kořeny musí mít stejně dlouhou cestu, jinak prahová hodnota 260 znaků
# dopadne na dvojčecí stromy rozdílně a parita by měřila pomůcku, ne chování.
foreach ($leaf in @('tool', 'natv', 'cancel', 'refuse')) {
    $leafRoot = Join-Path $base $leaf
    if (Test-Path -LiteralPath $leafRoot) { Remove-Item -LiteralPath $leafRoot -Recurse -Force }
}
New-Item -ItemType Directory -Path $base -Force | Out-Null
$toolRoot = Join-Path $base 'tool'
$nativeRoot = Join-Path $base 'natv'
$cancelRoot = Join-Path $base 'cancel'
$refuseRoot = Join-Path $base 'refuse'

$abi = [NtfsCompressionProbe]::spanky_native_version()
Write-Output ('ABI 0x{0:X8} expected=0x000D3200 ok={1}' -f $abi, ($abi -eq 0x000D3200))

New-Tree $toolRoot $BulkFiles
New-Tree $nativeRoot $BulkFiles
New-Tree $cancelRoot 0
New-Tree $refuseRoot 0

# Dočasná složka může mít kompresi zděděnou od rodiče; srovnávat má smysl jen
# ze stejného výchozího stavu, proto oba stromy předem nástrojově rozkomprimuju.
foreach ($leaf in @($toolRoot, $nativeRoot, $cancelRoot, $refuseRoot)) {
    Invoke-Tool $leaf $false | Out-Null
}
$baselineTool = Get-TreeState $toolRoot
$baselineNative = Get-TreeState $nativeRoot
Write-Output ('BASELINE entries_tool={0} entries_native={1} compressed_tool={2} compressed_native={3} expected_compressed=0' -f `
    $baselineTool.Count, $baselineNative.Count,
    (Count-By $baselineTool { param($r) (State $r) -eq '2' }),
    (Count-By $baselineNative { param($r) (State $r) -eq '2' }))

# 1) Zrušení před zavoláním: žádný verdikt a žádná změna jediné položky.
$before = Get-TreeState $cancelRoot
$cancelledRow = [NtfsCompressionProbe]::Sweep($cancelRoot, $true, $true)
$after = Get-TreeState $cancelRoot
$changed = 0
foreach ($key in $before.Keys) {
    if ($before[$key] -ne $after[$key]) { $changed++ }
}
Write-Output ('CANCEL row={0} entries_compared={1} states_changed={2}' -f $cancelledRow, $before.Count, $changed)

# 2) Odmítnutí bez verdiktu: volající si musí ponechat svůj vlastní postup.
$rows = @(
    [NtfsCompressionProbe]::Sweep('', $true, $false),
    [NtfsCompressionProbe]::Sweep('relative\path', $true, $false),
    [NtfsCompressionProbe]::Sweep((Join-Path $nativeRoot '*'), $true, $false),
    [NtfsCompressionProbe]::Sweep((Join-Path $base 'absent'), $true, $false),
    [NtfsCompressionProbe]::Sweep((Join-Path $refuseRoot 'link'), $true, $false)
)
Write-Output ('REFUSALS empty={0} relative={1} wildcard={2} absent={3} junction_root={4}' -f $rows)

# 3) Nástroj proti nativní cestě nad dvojčecími stromy.
$toolPass = Invoke-Tool $toolRoot $true
$nativeSw = [Diagnostics.Stopwatch]::StartNew()
$nativeRow = [NtfsCompressionProbe]::Sweep($nativeRoot, $true, $false)
$nativeSw.Stop()

$stateTool = Get-TreeState $toolRoot
$stateNative = Get-TreeState $nativeRoot
# Nástroj sám přestává dosáhnout na položky od 259 znaků celé cesty (naměřeno:
# adresář 259 ani soubor 268Compact /C nezměnil). Takové rozdíly jsou hlášené
# jako DIVERGENCE; cokoli jiného je chyba portu a musí zůstat nulové.
$declared = @()
$differences = @()
$compared = 0
foreach ($key in $stateTool.Keys) {
    if (-not $stateNative.Contains($key)) { $differences += "$key ABSENT_IN_NATIVE"; continue }
    if ((Source $stateTool[$key]) -ne (Source $stateNative[$key])) { continue }
    $compared++
    $a = State $stateTool[$key]
    $b = State $stateNative[$key]
    if ($a -eq $b) { continue }
    if ($a -eq '0' -and ($toolRoot.Length + 1 + $key.Length) -ge 259) { $declared += $key }
    else { $differences += ('{0} tool={1} native={2}' -f $key, $a, $b) }
}
Write-Output ('TREE tool_entries={0} native_entries={1} declared_deep={2}' -f `
    $stateTool.Count, $stateNative.Count, $declared.Count)
Write-Output ('SIGNAL control_reads={0} attribute_derived={1} same_source_pairs={2}' -f `
    (Count-By $stateTool { param($r) (Source $r) -eq '1' }),
    (Count-By $stateTool { param($r) (Source $r) -eq '0' }), $compared)
Write-Output ('NATIVE_ROW {0}' -f ($nativeRow -split "`t" -join ' / '))
Write-Output ('READ_SAMPLE tool=[' + ($stateTool['mid.txt'] -replace "`t", '/') +
    '] native=[' + ($stateNative['mid.txt'] -replace "`t", '/') + ']')
Write-Output ('PARITY_COMPRESS compared={0} unexplained={1} declared_deep={2}' -f `
    $compared, $differences.Count, $declared.Count)
foreach ($line in ($differences | Select-Object -First 6)) { Write-Output ('DIFF ' + $line) }
foreach ($key in $declared) {
    Write-Output ('DIVERGENCE path_length={0} tool_state={1} native_state={2}' -f `
        ($toolRoot.Length + 1 + $key.Length), (State $stateTool[$key]), (State $stateNative[$key]))
}

# 4) Bezpečnost: cíl spojení zůstává nedostihnutelný, ReadOnly se vrací.
Write-Output ('SAFETY junction_target tool={0} native={1}' -f `
    (State ([NtfsCompressionProbe]::Read((Join-Path $toolRoot 'outside\payload.txt'), $false))),
    (State ([NtfsCompressionProbe]::Read((Join-Path $nativeRoot 'outside\payload.txt'), $false))))
Write-Output ('SAFETY link_self tool={0} native={1} expected=0_and_0' -f `
    (State $stateTool['link']), (State $stateNative['link']))
Write-Output ('READONLY tool_attrs={0} native_attrs={1} match={2}' -f `
    ($stateTool['ro.txt'] -split "`t")[1], ($stateNative['ro.txt'] -split "`t")[1],
    (($stateTool['ro.txt'] -split "`t")[1] -eq ($stateNative['ro.txt'] -split "`t")[1]))
Write-Output ('UNICODE tool_state={0} native_state={1} zero_byte_tool={2} native={3}' -f `
    (State $stateTool[($stateTool.Keys | Where-Object { $_ -like '*ineni*' })]),
    (State $stateNative[($stateNative.Keys | Where-Object { $_ -like '*ineni*' })]),
    (State $stateTool['zero-byte.txt']), (State $stateNative['zero-byte.txt']))

# 5) Čítače po nástrojovém průchodu: druhý nativní průchod už nic nedělá.
$afterNativeRow = [NtfsCompressionProbe]::Sweep($nativeRoot, $true, $false)
$afterToolRow = [NtfsCompressionProbe]::Sweep($toolRoot, $true, $false)
$afterNative = Split-Row $afterNativeRow
$afterTool = Split-Row $afterToolRow
Write-Output ('IDEMPOTENCE native={0} tool_tree={1}' -f $afterNativeRow, $afterToolRow)
Write-Output ('COUNTER_CHECK native_applied={0} tool_applied={1} deep={2} native_skipped={3} tool_skipped={4} failed={5}/{6} entries={7}/{8}' -f `
    $afterNative.Applied, $afterTool.Applied, $declared.Count, $afterNative.Skipped,
    $afterTool.Skipped, $afterNative.Failed, $afterTool.Failed,
    $afterNative.Entries, $afterTool.Entries)
Write-Output ('ENTRY_DIFFERENCES tool_only={0} want=1' -f `
    (@($stateTool.Keys | Where-Object { (State $stateTool[$_]) -eq '0' -and $_ -notin $declared }).Count))

# 6) Dekomprese: obě cesty vrátí všechny položky do stavu 0.
$toolUp = Invoke-Tool $toolRoot $false
$nativeUpSw = [Diagnostics.Stopwatch]::StartNew()
$nativeUpRow = [NtfsCompressionProbe]::Sweep($nativeRoot, $false, $false)
$nativeUpSw.Stop()
$stateToolUp = Get-TreeState $toolRoot
$stateNativeUp = Get-TreeState $nativeRoot
Write-Output ('NATIVE_UNCOMPRESS row={0}' -f (($nativeUpRow -split "`t") -join ' / '))
Write-Output ('ZEROED native_nonzero={0} tool_nonzero={1} want=0/{2}' -f `
    (Count-By $stateNativeUp { param($r) (State $r) -ne '0' }),
    (Count-By $stateToolUp { param($r) (State $r) -ne '0' }), $declared.Count)

Write-Output ('TIME compress_tool_ms={0:N1} compress_native_ms={1:N1} speedup={2:N2}x' -f `
    $toolPass.Ms, $nativeSw.Elapsed.TotalMilliseconds,
    ($toolPass.Ms / [Math]::Max(1.0, $nativeSw.Elapsed.TotalMilliseconds)))
Write-Output ('TIME decompress_tool_ms={0:N1} decompress_native_ms={1:N1} speedup={2:N2}x' -f `
    $toolUp.Ms, $nativeUpSw.Elapsed.TotalMilliseconds,
    ($toolUp.Ms / [Math]::Max(1.0, $nativeUpSw.Elapsed.TotalMilliseconds)))
Write-Output ('TOOL_OUTPUT {0}' -f ($toolPass.Out -replace '\s+', ' '))
Remove-Item -LiteralPath $base -Recurse -Force
