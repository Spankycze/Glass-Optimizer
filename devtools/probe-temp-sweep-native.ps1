param([int]$BulkFiles = 400)
$ErrorActionPreference = 'Stop'

# 17.172.0: úklid USER TEMP bez managed průchodu.
#
# Jednotkou parity je počítadlový řádek a konečný stav stromu. Dva identické
# stromy projdou jednou managed traverzou (přesně podle SafeTempCleanupService.
# Scan) a podruhé nativním jednopassovým průchodem; srovnávají se oba řádky
# pole po poli a seznam souborů, které zůstaly.
#
# Strom záměrně obsahuje každé rozhodnutí ochrany: starý obyčejný soubor,
# čerstvý soubor, soubor jen pro čtení, soubor se systémovým příznakem, skrytý
# soubor (ten se smaže), uzly spojení (do nichž se nevstupuje), chráněné
# katalogové názvy GPU/Shader cache i s jejich starým obsahem, vnořené adresáře
# a další položky nad limit MAX_PATH. Oba průchody musí nechat na konci stejný
# strom, jinak port mění bezpečnostní pravidlo, ne jen rychlost.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

public static class TempSweepProbe
{
    private const string Dll = @"$dllPath";
    private const int RowBytes = 8 * 20 + 7 + 2;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_sweep_temp_files_utf8(
        string root, int delete, long minAgeTicks, long maxVisited, long maxDirectories,
        nint cancel, nint buffer, nuint capacity);

    private static bool Unsafe(FileAttributes a)
    {
        return (a & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0;
    }

    private static readonly string[] ProtectedNames = new string[]
    {
        "ShaderCache", "GPUCache", "D3DSCache", "DXCache", "GLCache", "NV_Cache",
        "DawnCache", "GrShaderCache", "Code Cache"
    };

    private static bool Protected(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        foreach (string candidate in ProtectedNames)
            if (name.Equals(candidate, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool Inside(string path, string root, string scope)
    {
        string normalized = Path.GetFullPath(path);
        return normalized.Equals(root, StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith(scope, StringComparison.OrdinalIgnoreCase);
    }

    private static long AddSaturated(long x, long y)
    {
        return y > 0 && x > long.MaxValue - y ? long.MaxValue : x + y;
    }

    // Přesná kopie managed traverzy, tedy tvari, kterou nativní cesta nahrazuje.
    public static string ManagedSweep(string root, bool delete, TimeSpan minimumAge,
        int maxFiles, int maxDirectories)
    {
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string scope = normalized + Path.DirectorySeparatorChar;
        DateTime cutoff = DateTime.UtcNow - minimumAge;
        var directories = new Stack<string>();
        directories.Push(normalized);
        int dirs = 0, visited = 0, eligible = 0, removed = 0, skipped = 0, failed = 0;
        long candidateBytes = 0, removedBytes = 0;
        bool truncated = false;

        while (directories.Count > 0)
        {
            if (++dirs > maxDirectories) { truncated = true; break; }
            string directory = directories.Pop();
            if (!Inside(directory, normalized, scope)) { skipped++; continue; }
            try
            {
                var current = new DirectoryInfo(directory);
                if (!current.Exists || Unsafe(current.Attributes)) { skipped++; continue; }
                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    if (++visited > maxFiles) { truncated = true; break; }
                    if (!Inside(entry, normalized, scope)) { skipped++; continue; }
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(entry);
                        if (Unsafe(attributes)) { skipped++; continue; }
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            if (Protected(entry)) { skipped++; continue; }
                            directories.Push(entry);
                            continue;
                        }
                        var file = new FileInfo(entry);
                        if ((attributes & FileAttributes.ReadOnly) != 0 || file.LastWriteTimeUtc > cutoff)
                        {
                            skipped++;
                            continue;
                        }
                        long size = file.Length;
                        eligible++;
                        candidateBytes = AddSaturated(candidateBytes, size);
                        if (!delete) continue;
                        file.Refresh();
                        if (!file.Exists || Unsafe(file.Attributes) ||
                            (file.Attributes & FileAttributes.ReadOnly) != 0 ||
                            file.LastWriteTimeUtc > cutoff)
                        {
                            skipped++;
                            continue;
                        }
                        File.Delete(entry);
                        if (!File.Exists(entry)) { removed++; removedBytes = AddSaturated(removedBytes, size); }
                        else failed++;
                    }
                    catch (IOException) { failed++; }
                    catch (UnauthorizedAccessException) { failed++; }
                    catch (System.Security.SecurityException) { failed++; }
                }
            }
            catch (IOException) { failed++; }
            catch (UnauthorizedAccessException) { failed++; }
            catch (System.Security.SecurityException) { failed++; }
            if (truncated) break;
        }
        return visited + "\t" + eligible + "\t" + removed + "\t" + skipped + "\t" + failed +
               "\t" + candidateBytes + "\t" + removedBytes + "\t" + (truncated ? 1 : 0);
    }

    public static string NativeSweep(string root, bool delete, TimeSpan minimumAge,
        int maxFiles, int maxDirectories)
    {
        byte[] row = new byte[RowBytes];
        GCHandle pinned = GCHandle.Alloc(row, GCHandleType.Pinned);
        try
        {
            nint written = spanky_sweep_temp_files_utf8(root, delete ? 1 : 0,
                minimumAge.Ticks, maxFiles, maxDirectories, (nint)0,
                pinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0) return "no-verdict:" + written;
            return System.Text.Encoding.UTF8.GetString(row, 0, (int)written).TrimEnd('\n');
        }
        finally { pinned.Free(); }
    }

    public static List<string> Remaining(string root)
    {
        var list = new List<string>();
        string prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        foreach (string path in Directory.EnumerateFileSystemEntries(prefix, "*", SearchOption.AllDirectories))
            list.Add(path.Substring(prefix.Length).Replace('/', '\\').ToLowerInvariant());
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}
"@

function New-SweepTree {
    param([string]$Base)
    $age = (Get-Date).AddHours(-25)
    $fresh = Get-Date
    New-Item -ItemType Directory -Path $Base -Force | Out-Null

    $ordinary = @(0..($BulkFiles - 1) | ForEach-Object { "f{0:d4}.tmp" -f $_ })
    foreach ($name in $ordinary) {
        $p = Join-Path $Base $name
        [IO.File]::WriteAllText($p, ('x' * (64 + ([int][char]$name[1]))))
        [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
    }

    $nested = Join-Path $Base 'deep\nest\ed\d4'
    New-Item -ItemType Directory -Path $nested -Force | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        $p = Join-Path $nested ("n{0:d2}.bin" -f $i)
        [IO.File]::WriteAllText($p, 'y' * 200)
        [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
    }

    $young = Join-Path $Base 'young.log'
    [IO.File]::WriteAllText($young, 'fresh')
    [IO.File]::SetLastWriteTimeUtc($young, $fresh.ToUniversalTime())

    $readonly = Join-Path $Base 'locked.cfg'
    [IO.File]::WriteAllText($readonly, 'ro')
    [IO.File]::SetLastWriteTimeUtc($readonly, $age.ToUniversalTime())
    [IO.File]::SetAttributes($readonly, ([IO.FileAttributes]::ReadOnly))

    $system = Join-Path $Base 'sysmark.dat'
    [IO.File]::WriteAllText($system, 'sys')
    [IO.File]::SetLastWriteTimeUtc($system, $age.ToUniversalTime())
    [IO.File]::SetAttributes($system, ([IO.FileAttributes]::System))

    $hidden = Join-Path $Base '.hidden.tmp'
    [IO.File]::WriteAllText($hidden, 'hid')
    [IO.File]::SetLastWriteTimeUtc($hidden, $age.ToUniversalTime())
    [IO.File]::SetAttributes($hidden, ([IO.FileAttributes]::Hidden))

    foreach ($cacheName in 'GPUCache', 'ShaderCache') {
        $cache = Join-Path $Base $cacheName
        New-Item -ItemType Directory -Path $cache -Force | Out-Null
        for ($i = 0; $i -lt 5; $i++) {
            $p = Join-Path $cache ("data_{0}" -f $i)
            [IO.File]::WriteAllText($p, 'c' * 300)
            [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
        }
        $inside = Join-Path $cache 'nested'
        New-Item -ItemType Directory -Path $inside -Force | Out-Null
        $p = Join-Path $inside 'deep.tmp'
        [IO.File]::WriteAllText($p, 'd' * 10)
        [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
    }

    $linkTarget = Join-Path $Base 'target'
    New-Item -ItemType Directory -Path $linkTarget -Force | Out-Null
    $p = Join-Path $linkTarget 'keep.tmp'
    [IO.File]::WriteAllText($p, 'keepme')
    [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
    $junction = Join-Path $Base 'linked'
    New-Item -ItemType Junction -Path $junction -Target $linkTarget | Out-Null

    $longDir = Join-Path $Base ('l' * 120)
    New-Item -ItemType Directory -Path $longDir -Force | Out-Null
    $deep = $longDir
    for ($i = 0; $i -lt 3; $i++) {
        $deep = Join-Path $deep ('d' * 60)
        New-Item -ItemType Directory -Path $deep -Force | Out-Null
    }
    $p = Join-Path $deep 'long.tmp'
    [IO.File]::WriteAllText($p, 'longpath')
    [IO.File]::SetLastWriteTimeUtc($p, $age.ToUniversalTime())
}

$rootParent = Join-Path $env:LOCALAPPDATA ('Temp\spanky-temp-sweep-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $rootParent -Force | Out-Null
$minimumAge = [TimeSpan]::FromHours(24)
$maxFiles = 30000
$maxDirs = 5000
$diffs = @()

try {
    # 1) Náhled: oba průchody musejí vrátit stejná čísla a nic nesmí zmizet.
    foreach ($pair in @('preview-a', 'preview-b')) {
        New-SweepTree -Base (Join-Path $rootParent $pair)
    }
    $pa = Join-Path $rootParent 'preview-a'
    $pb = Join-Path $rootParent 'preview-b'
    $swA = [Diagnostics.Stopwatch]::StartNew()
    $managedPreview = [TempSweepProbe]::ManagedSweep($pa, $false, $minimumAge, $maxFiles, $maxDirs)
    $swA.Stop()
    $managedMs = [Math]::Round($swA.Elapsed.TotalMilliseconds, 1)
    $swB = [Diagnostics.Stopwatch]::StartNew()
    $nativePreview = [TempSweepProbe]::NativeSweep($pb, $false, $minimumAge, $maxFiles, $maxDirs)
    $swB.Stop()
    $nativeMs = [Math]::Round($swB.Elapsed.TotalMilliseconds, 1)
    Write-Output "PREVIEW managed $managedPreview  (${managedMs} ms)"
    Write-Output "PREVIEW native  $nativePreview  (${nativeMs} ms)"
    if ($managedPreview -ne $nativePreview) { $diffs += "preview rows differ: '$managedPreview' vs '$nativePreview'" }
    $remA = [TempSweepProbe]::Remaining($pa)
    $remB = [TempSweepProbe]::Remaining($pb)
    if ($remA.Count -ne $remB.Count) { $diffs += "preview tree size differs: $($remA.Count) vs $($remB.Count)" }
    for ($i = 0; $i -lt [Math]::Min($remA.Count, $remB.Count); $i++) {
        if ($remA[$i] -ne $remB[$i]) { $diffs += "preview entry $i differs: $($remA[$i]) vs $($remB[$i])"; break }
    }

    # 2) Smazání: dva stejnstromy, každý jinou cestou, pak srovnání stavu.
    foreach ($pair in @('clean-a', 'clean-b')) {
        New-SweepTree -Base (Join-Path $rootParent $pair)
    }
    $ca = Join-Path $rootParent 'clean-a'
    $cb = Join-Path $rootParent 'clean-b'
    $swC = [Diagnostics.Stopwatch]::StartNew()
    $managedClean = [TempSweepProbe]::ManagedSweep($ca, $true, $minimumAge, $maxFiles, $maxDirs)
    $swC.Stop()
    $managedCleanMs = [Math]::Round($swC.Elapsed.TotalMilliseconds, 1)
    $swD = [Diagnostics.Stopwatch]::StartNew()
    $nativeClean = [TempSweepProbe]::NativeSweep($cb, $true, $minimumAge, $maxFiles, $maxDirs)
    $swD.Stop()
    $nativeCleanMs = [Math]::Round($swD.Elapsed.TotalMilliseconds, 1)
    Write-Output "CLEAN   managed $managedClean  (${managedCleanMs} ms)"
    Write-Output "CLEAN   native  $nativeClean  (${nativeCleanMs} ms)"
    if ($managedClean -ne $nativeClean) { $diffs += "clean rows differ: '$managedClean' vs '$nativeClean'" }
    $leftA = [TempSweepProbe]::Remaining($ca)
    $leftB = [TempSweepProbe]::Remaining($cb)
    if ($leftA.Count -ne $leftB.Count) { $diffs += "final tree size differs: $($leftA.Count) vs $($leftB.Count)" }
    for ($i = 0; $i -lt [Math]::Min($leftA.Count, $leftB.Count); $i++) {
        if ($leftA[$i] -ne $leftB[$i]) { $diffs += "final entry $i differs: $($leftA[$i]) vs $($leftB[$i])"; break }
    }

    # 3) Ochrana: hájené položky musí zůstat, obyčejné staré soubory musely
    #    zmizet, a uzel spojení musí přežít jako spojení (průchod do něj nevstoupí).
    foreach ($keep in '\young.log', '\locked.cfg', '\sysmark.dat', '\GPUCache\data_0',
                     '\GPUCache\nested\deep.tmp', '\ShaderCache\data_4') {
        foreach ($tree in @($ca, $cb)) {
            if (-not (Test-Path -LiteralPath ($tree + $keep))) { $diffs += "protected entry gone: $tree$keep" }
        }
    }
    foreach ($gone in '\f0000.tmp', '\f0399.tmp', '\deep\nest\ed\d4\n05.bin', '\.hidden.tmp') {
        foreach ($tree in @($ca, $cb)) {
            if (Test-Path -LiteralPath ($tree + $gone)) { $diffs += "sweep left an ordinary old file: $tree$gone" }
        }
    }
    foreach ($tree in @($ca, $cb)) {
        $link = $tree + '\linked'
        if (-not (Test-Path -LiteralPath $link)) { $diffs += "junction was removed: $tree"; continue }
        $attrs = [IO.DirectoryInfo]::new($link).Attributes
        if (($attrs -band [IO.FileAttributes]::ReparsePoint) -eq 0) {
            $diffs += "junction lost its reparse attribute: $tree"
        }
    }

    # 4) Idotence: druhý nativní průchod nesmí nic smazat ani přidat.
    $again = [TempSweepProbe]::NativeSweep($cb, $true, $minimumAge, $maxFiles, $maxDirs)
    $againCells = $again.Split("`t")
    if ($againCells.Count -eq 8 -and [int]$againCells[2] -ne 0) {
        $diffs += "second native sweep removed $($againCells[2]) more files, so the pass is not idempotent"
    }
    Write-Output "IDEMPOTENT native $again"

    if ($diffs.Count -eq 0) {
        Write-Output ("PROBE_PARITY_OK entries=" + $remA.Count +
            " previewManagedMs=$managedMs previewNativeMs=$nativeMs" +
            " cleanManagedMs=$managedCleanMs cleanNativeMs=$nativeCleanMs")
    } else {
        foreach ($d in $diffs) { Write-Output "DIFF: $d" }
        Write-Output ("PROBE_PARITY_FAILED count=" + $diffs.Count)
        exit 1
    }
}
finally {
    Remove-Item -LiteralPath $rootParent -Recurse -Force -ErrorAction SilentlyContinue
}
