param([int]$Rounds = 7)
$ErrorActionPreference = 'Stop'

# Měří a porovnává tři zbývající managed cesty, pro které už existuje hotový
# native export: trim žurnálu, velikost adresáře a inventura adaptérů.
# Żádná mutace systému: journal se kopíruje do dočasného adresáře.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$coreDll = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\bin\Release\net11.0-windows10.0.26100.0\win-x64\SpankyhoOptimizer.Core.dll'
$journal = 'C:\ProgramData\SpankyhoOptimizer\operation-journal.jsonl'
$scratch = Join-Path $env:LOCALAPPDATA 'Temp\spanky-davka90'
New-Item -ItemType Directory -Force -Path $scratch | Out-Null

Add-Type -Language CSharp -TypeDefinition @"
#nullable enable
#pragma warning disable CS8600, CS8602, CS8604, CS8605, CS8625
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

public static class Davka90Probe
{
    public static string CorePath = string.Empty;
    public static string DllPath = string.Empty;

    private static Assembly? _core;
    private static Type? _facade;
    private static MethodInfo? _tail;
    private static MethodInfo? _usage;
    private static MethodInfo? _adapters;

    public static string Init()
    {
        try
        {
            NativeLibrary.Load(DllPath);
            _core = Assembly.LoadFrom(CorePath);
            _facade = _core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
            const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            _tail = _facade.GetMethod("TryReadJournalTail", All);
            _usage = _facade.GetMethod("TryGetDirectoryUsage", All);
            _adapters = _facade.GetMethod("TryGetMtuAdapterSnapshot", All);
            if (_tail is null || _usage is null || _adapters is null) return "chybi facade metoda";
            return string.Empty;
        }
        catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
    }

    public static long AllocNow() => GC.GetTotalAllocatedBytes(true);

    // ---- 1) trim žurnálu -------------------------------------------------
    public static string ManagedTrim(string path, out string result, out long alloc)
    {
        result = string.Empty;
        long before = GC.GetTotalAllocatedBytes(true);
        var sw = Stopwatch.StartNew();
        string[] lines = File.ReadAllLines(path);
        string[] tail = lines.TakeLast(2500).ToArray();
        string trimmed = string.Join(Environment.NewLine, tail) + Environment.NewLine;
        long bytes = Encoding.UTF8.GetByteCount(trimmed);
        sw.Stop();
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        result = trimmed;
        return sw.Elapsed.TotalMilliseconds.ToString("F3") + " rid=" + lines.Length + " out=" + bytes;
    }

    public static string NativeTrim(string path, out string result, out long alloc)
    {
        result = string.Empty;
        long before = GC.GetTotalAllocatedBytes(true);
        var sw = Stopwatch.StartNew();
        object[] args = { path, 2500, default(System.Threading.CancellationToken), Array.Empty<string>() };
        bool ok = (bool)_tail!.Invoke(null, args)!;
        if (!ok) { sw.Stop(); alloc = 0; return "NATIVE-ODMITNUTO"; }
        string[] tail = (string[])args[3];
        string trimmed = string.Join(Environment.NewLine, tail) + Environment.NewLine;
        long bytes = Encoding.UTF8.GetByteCount(trimmed);
        sw.Stop();
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        result = trimmed;
        return sw.Elapsed.TotalMilliseconds.ToString("F3") + " rid=" + tail.Length + " out=" + bytes;
    }

    // ---- 2) velikost adresáře -------------------------------------------
    public static long ManagedDirectorySize(string path, int maxFiles)
    {
        long total = 0; int count = 0;
        foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try { total += new FileInfo(f).Length; } catch { }
            if (++count >= maxFiles) break;
        }
        return total;
    }

    public static string NativeDirectoryUsage(string path, out long total, out long alloc)
    {
        total = -1;
        long before = GC.GetTotalAllocatedBytes(true);
        object[] args = { path, default(System.Threading.CancellationToken), null };
        bool ok = (bool)_usage!.Invoke(null, args)!;
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        if (!ok) return "NATIVE-ODMITNUTO";
        // DirectoryUsage je record struct se jmény Files/TotalBytes/…
        object usage = args[2]!;
        object? bytes = usage.GetType().GetProperty("TotalBytes")?.GetValue(usage);
        object? files = usage.GetType().GetProperty("Files")?.GetValue(usage);
        total = Convert.ToInt64(bytes);
        return "files=" + files + " bytes=" + bytes;
    }

    // ---- 3) adaptéry -----------------------------------------------------
    public static string BclUpNames(out HashSet<string> names, out long alloc)
    {
        long before = GC.GetTotalAllocatedBytes(true);
        names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            if (nic.OperationalStatus == OperationalStatus.Up) names.Add(nic.Name);
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        return string.Join(",", names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
    }

    public static string BclDnsMap(out Dictionary<string, string> map, out long alloc)
    {
        long before = GC.GetTotalAllocatedBytes(true);
        map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                map[nic.Name] = string.Join(",", nic.GetIPProperties().DnsAddresses
                    .Select(x => x.ToString()).Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase));
            }
            catch { map[nic.Name] = string.Empty; }
        }
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        return string.Join(";", map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value));
    }

    public static string NativeUpNames(out HashSet<string> names, out long alloc)
    {
        long before = GC.GetTotalAllocatedBytes(true);
        names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        object? rows = _adapters!.Invoke(null, Array.Empty<object>());
        if (rows is null) { alloc = 0; return "NATIVE-ODMITNUTO"; }
        foreach (object row in (IEnumerable)rows)
        {
            ITuple t = (ITuple)row;
            // Name, Description, Type, IsUp, Speed, Mtu, Ipv4Index, Ipv6Index, Gateway, Dns, …
            if (Convert.ToBoolean(t[3])) names.Add((string)t[0]);
        }
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        return string.Join(",", names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
    }

    public static string NativeDnsMap(out Dictionary<string, string> map, out long alloc)
    {
        long before = GC.GetTotalAllocatedBytes(true);
        map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        object? rows = _adapters!.Invoke(null, Array.Empty<object>());
        if (rows is null) { alloc = 0; return "NATIVE-ODMITNUTO"; }
        foreach (object row in (IEnumerable)rows)
        {
            ITuple t = (ITuple)row;
            string[] dns = (string[])t[9];
            map[(string)t[0]] = string.Join(",", dns);
        }
        alloc = GC.GetTotalAllocatedBytes(true) - before;
        return string.Join(";", map.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value));
    }
}
"@

[Davka90Probe]::DllPath = $dllPath
[Davka90Probe]::CorePath = $coreDll
$init = [Davka90Probe]::Init()
if ($init) { throw "Init: $init" }
Write-Host "facade OK"

# ---- journal -------------------------------------------------------------
$copy = Join-Path $scratch 'journal-copy.jsonl'
Copy-Item $journal $copy -Force
Write-Host ("zdroj: {0} B" -f (Get-Item $copy).Length)
$managedInfo = ''; $nativeInfo = ''; $mA = 0L; $nA = 0L
$bestM = [double]::MaxValue; $bestN = [double]::MaxValue
$managedText = $null; $nativeText = $null
for ($i = 0; $i -lt $Rounds; $i++) {
    $alloc = 0L
    $info = [Davka90Probe]::ManagedTrim($copy, [ref]$managedText, [ref]$alloc)
    $ms = [double]($info.Split(' ')[0])
    if ($ms -lt $bestM) { $bestM = $ms; $managedInfo = $info; $mA = $alloc }
    $alloc2 = 0L
    $info2 = [Davka90Probe]::NativeTrim($copy, [ref]$nativeText, [ref]$alloc2)
    $ms2 = [double]($info2.Split(' ')[0])
    if ($ms2 -lt $bestN) { $bestN = $ms2; $nativeInfo = $info2; $nA = $alloc2 }
}
Write-Host ("journal managed : {0} ms  allok {1:N0} B  ({2})" -f $bestM, $mA, $managedInfo)
Write-Host ("journal native  : {0} ms  allok {1:N0} B  ({2})" -f $bestN, $nA, $nativeInfo)
Write-Host ("journal vysledek: {0} (shodny byte-po-byte: {1})" -f `
    $(if ($managedText -eq $nativeText) { 'STEJNY' } else { 'ODLISNY' }), $(if ($managedText -eq $nativeText) { 'ano' } else { 'ne' }))
if ($managedText -ne $nativeText) {
    Write-Host ("  delka managed={0} native={1}" -f $managedText.Length, ($nativeText | Out-String).Length)
    $mFirst = ($managedText -split "`r?`n")[0]; $nFirst = ($nativeText -split "`r?`n")[0]
    Write-Host ("  1. radek managed: " + $mFirst.Substring(0, [Math]::Min(60, $mFirst.Length)))
    if ($nativeText) { Write-Host ("  1. radek native : " + $nFirst.Substring(0, [Math]::Min(60, $nFirst.Length))) }
}

# ---- adresar -------------------------------------------------------------
$crash = Join-Path $env:LOCALAPPDATA 'CrashDumps'
$bestMd = [double]::MaxValue; $bestNd = [double]::MaxValue
$mBytes = 0L; $nBytes = -1L; $usageInfo = ''; $nAd = 0L; $mAd = 0L
for ($i = 0; $i -lt $Rounds; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $mBytes = [Davka90Probe]::ManagedDirectorySize($crash, 20000)
    $sw.Stop()
    if ($sw.Elapsed.TotalMilliseconds -lt $bestMd) { $bestMd = $sw.Elapsed.TotalMilliseconds }
    $alloc3 = 0L
    $u = [Davka90Probe]::NativeDirectoryUsage($crash, [ref]$nBytes, [ref]$alloc3)
    if ($u -notlike 'NATIVE*') { $usageInfo = $u; $nAd = $alloc3 }
}
Write-Host ("adresar managed : {0:N3} ms  allok {1:N0} B  bytes={2}" -f $bestMd, 0, $mBytes)
Write-Host ("adresar native  : allok {0:N0} B  {1} bytes={2} shoda={3}" -f $nAd, $usageInfo, $nBytes, $(if ($nBytes -eq $mBytes) { 'ano' } else { 'NE' }))

# ---- adaptéry ------------------------------------------------------------
$bMup = ''; $bNap = ''; $mUp = ''; $nUp = ''; $mAa = 0L; $nAa = 0L
$bestMb = [double]::MaxValue; $bestNb = [double]::MaxValue
for ($i = 0; $i -lt $Rounds; $i++) {
    $allocB = 0L
    $sw1 = [System.Diagnostics.Stopwatch]::StartNew()
    $up = [Davka90Probe]::BclUpNames([ref]$mUp, [ref]$allocB)
    $sw1.Stop()
    if ($sw1.Elapsed.TotalMilliseconds -lt $bestMb) { $bestMb = $sw1.Elapsed.TotalMilliseconds; $bMup = $up; $mAa = $allocB }
    $allocC = 0L
    $sw2 = [System.Diagnostics.Stopwatch]::StartNew()
    $nup = [Davka90Probe]::NativeUpNames([ref]$nUp, [ref]$allocC)
    $sw2.Stop()
    if ($sw2.Elapsed.TotalMilliseconds -lt $bestNb) { $bestNb = $sw2.Elapsed.TotalMilliseconds; $bNap = $nup; $nAa = $allocC }
}
Write-Host ("adapter BCL Up  : {0:N3} ms  allok {1:N0} B" -f $bestMb, $mAa)
Write-Host ("adapter native  : {0:N3} ms  allok {1:N0} B" -f $bestNb, $nAa)
Write-Host ("adapter BCL     : $bMup")
Write-Host ("adapter native  : $bNap")

$mapB = $null; $mapN = $null
$bDns = ''; $nDns = ''; $aB = 0L; $aN = 0L
$bestBd = [double]::MaxValue; $bestNd2 = [double]::MaxValue
for ($i = 0; $i -lt $Rounds; $i++) {
    $al = 0L
    $sw3 = [System.Diagnostics.Stopwatch]::StartNew()
    $db = [Davka90Probe]::BclDnsMap([ref]$mapB, [ref]$al)
    $sw3.Stop()
    if ($sw3.Elapsed.TotalMilliseconds -lt $bestBd) { $bestBd = $sw3.Elapsed.TotalMilliseconds; $bDns = $db; $aB = $al }
    $al2 = 0L
    $sw4 = [System.Diagnostics.Stopwatch]::StartNew()
    $dn = [Davka90Probe]::NativeDnsMap([ref]$mapN, [ref]$al2)
    $sw4.Stop()
    if ($sw4.Elapsed.TotalMilliseconds -lt $bestNd2) { $bestNd2 = $sw4.Elapsed.TotalMilliseconds; $nDns = $dn; $aN = $al2 }
}
Write-Host ("adapter BCL DNS : {0:N3} ms  allok {1:N0} B  ({2} adapt)" -f $bestBd, $aB, $mapB.Count)
Write-Host ("adapter nat DNS : {0:N3} ms  allok {1:N0} B  ({2} adapt)" -f $bestNd2, $aN, $mapN.Count)
$missing = @($mapB.Keys | Where-Object { -not $mapN.ContainsKey($_) })
$extra = @($mapN.Keys | Where-Object { -not $mapB.ContainsKey($_) })
$diffs = @()
foreach ($k in $mapB.Keys) {
    if ($mapN.ContainsKey($k) -and $mapB[$k] -ne $mapN[$k]) { $diffs += "$k : BCL='" + $mapB[$k] + "' native='" + $mapN[$k] + "'" }
}
Write-Host ("DNS parita      : chybí={0} navíc={1} odlisnych={2}" -f $missing.Count, $extra.Count, $diffs.Count)
foreach ($d in $diffs) { Write-Host ("  " + $d) }
foreach ($m in $missing) { Write-Host ("  BCL navic: $m (Up=" + $($mUp -split ',' | Where-Object { $_ -eq $m }).Count + ")") }
foreach ($e in $extra) { Write-Host ("  native navic: $e") }
Write-Host ("Up množiny      : " + $(if ($mUp.Count -eq $nUp.Count -and -not (Compare-Object @($mUp) @($nUp))) { 'SHODNE' } else { 'ODLISNE' }))
