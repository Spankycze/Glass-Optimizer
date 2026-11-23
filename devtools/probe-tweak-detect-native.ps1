param([int]$Repeats = 7)
$ErrorActionPreference = 'Stop'

# TweakEngine.DetectRegistryHive answers "is this tweak applied" with a value
# read AND a separate kind query, and the managed kind query enumerates every
# value name of the key to prove the name exists. The native point read already
# returns type and data from one RegQueryValueExW. This probe runs both readers
# over the whole production DWORD table, compares every verdict, and times them.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$services = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Services'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

public static class TweakDetectProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_read_registry_value_utf8(
        int hive, uint view, IntPtr subkey, IntPtr name, IntPtr buffer, nint capacity);

    // verdict grammar, identical on both paths:
    //   a = the key opened and does not carry the name
    //   n = the value exists but is not REG_DWORD
    //   0 / 1 = the applied verdict the engine computes
    public static string Managed(string[] hives, string[] paths, string[] names, long[] on, out double ms)
    {
        var sb = new StringBuilder();
        var sw = Stopwatch.StartNew();
        var baseByHive = new Dictionary<string, RegistryKey>(StringComparer.Ordinal)
        {
            ["HKLM"] = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
            ["HKCU"] = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
        };
        var opened = new Dictionary<string, RegistryKey>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < paths.Length; i++)
        {
            string keyPath = hives[i] + '\\' + paths[i];
            if (!opened.TryGetValue(keyPath, out RegistryKey key))
            {
                try { key = baseByHive[hives[i]].OpenSubKey(paths[i], false); }
                catch { key = null; }
                opened[keyPath] = key;
            }
            if (key == null) { sb.Append('x'); continue; }
            object raw = key.GetValue(names[i]);
            if (raw == null) { sb.Append('a'); continue; }
            if (key.GetValueKind(names[i]) != RegistryValueKind.DWord) { sb.Append('n'); continue; }
            long stored = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            sb.Append(stored == on[i] ? '1' : '0');
        }
        sw.Stop();
        ms = sw.Elapsed.TotalMilliseconds;
        foreach (var k in opened.Values) k?.Dispose();
        baseByHive["HKLM"].Dispose();
        baseByHive["HKCU"].Dispose();
        return sb.ToString();
    }

    // Same grouping, but the kind is taken from the object the read already
    // returned instead of a second registry query: REG_DWORD is the only kind
    // the runtime hands back as Int32, so the type check is equivalent to the
    // kind check and costs nothing.
    public static string ManagedSingle(string[] hives, string[] paths, string[] names, long[] on, out double ms)
    {
        var sb = new StringBuilder();
        var sw = Stopwatch.StartNew();
        var baseByHive = new Dictionary<string, RegistryKey>(StringComparer.Ordinal)
        {
            ["HKLM"] = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
            ["HKCU"] = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
        };
        var opened = new Dictionary<string, RegistryKey>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < paths.Length; i++)
        {
            string keyPath = hives[i] + '\\' + paths[i];
            if (!opened.TryGetValue(keyPath, out RegistryKey key))
            {
                try { key = baseByHive[hives[i]].OpenSubKey(paths[i], false); }
                catch { key = null; }
                opened[keyPath] = key;
            }
            if (key == null) { sb.Append('x'); continue; }
            object raw = key.GetValue(names[i]);
            if (raw == null) { sb.Append('a'); continue; }
            sb.Append(raw is int dwordValue && (long)dwordValue == on[i] ? '1' : '0');
        }
        sw.Stop();
        ms = sw.Elapsed.TotalMilliseconds;
        foreach (var k in opened.Values) k?.Dispose();
        baseByHive["HKLM"].Dispose();
        baseByHive["HKCU"].Dispose();
        return sb.ToString();
    }

    private static string DecodeCell(string cell)
    {
        if (cell.IndexOf('^') < 0) return cell;
        var sb = new StringBuilder(cell.Length);
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] != '^' || i + 1 >= cell.Length) { sb.Append(cell[i]); continue; }
            switch (cell[++i])
            {
                case '^': sb.Append('^'); break;
                case 'I': sb.Append('\t'); break;
                case 'J': sb.Append('\n'); break;
                case 'M': sb.Append('\r'); break;
                case 'Z': sb.Append('\0'); break;
                default: return null;
            }
        }
        return sb.ToString();
    }

    public static string Native(string[] hives, string[] paths, string[] names, long[] on, out double ms)
    {
        var sb = new StringBuilder();
        // The same reader the managed facade uses: one call with the cached
        // hint; a negative answer below -1 is the exact size needed, so grow
        // and repeat, and only -1 means the core refused to give a verdict.
        int hint = 4096;
        var buffer = Marshal.AllocHGlobal(hint);
        var sw = Stopwatch.StartNew();
        try
        {
            for (int i = 0; i < paths.Length; i++)
            {
                int hive = hives[i] == "HKLM" ? 0 : 1;
                IntPtr sub = Marshal.StringToHGlobalUni(paths[i]);
                IntPtr val = Marshal.StringToHGlobalUni(names[i]);
                try
                {
                    nint written = spanky_read_registry_value_utf8(hive, 1, sub, val, buffer, hint);
                    if (written < 0 && written != -1)
                    {
                        int required = (int)(-written);
                        if (required > hint)
                        {
                            Marshal.FreeHGlobal(buffer);
                            hint = required;
                            buffer = Marshal.AllocHGlobal(hint);
                        }
                        written = spanky_read_registry_value_utf8(hive, 1, sub, val, buffer, hint);
                    }
                    if (written <= 0) { sb.Append('x'); continue; }
                    byte[] bytes = new byte[written - 1];
                    Marshal.Copy(buffer, bytes, 0, bytes.Length);
                    string text = Encoding.UTF8.GetString(bytes);
                    if (text == "-") { sb.Append('a'); continue; }
                    string[] cells = text.Split('\t');
                    if (cells.Length != 2 || !int.TryParse(cells[0], NumberStyles.None,
                        CultureInfo.InvariantCulture, out int kind)) { sb.Append('x'); continue; }
                    if (kind != 4) { sb.Append('n'); continue; }
                    if (!uint.TryParse(cells[1], NumberStyles.None, CultureInfo.InvariantCulture,
                        out uint dword)) { sb.Append('x'); continue; }
                    sb.Append(unchecked((int)dword) == on[i] ? '1' : '0');
                }
                finally { Marshal.FreeHGlobal(sub); Marshal.FreeHGlobal(val); }
            }
        }
        finally { sw.Stop(); Marshal.FreeHGlobal(buffer); ms = sw.Elapsed.TotalMilliseconds; }
        return sb.ToString();
    }
}
"@

$pattern = 'TweakFactory\.Dword\("(?<id>[^"]+)"[^;]*?RegistryHive\.(?<hive>LocalMachine|CurrentUser)[^;]*?"(?<path>(?:[^"\\]|\\.)*)"\s*,\s*"(?<name>(?:[^"\\]|\\.)*)"\s*,\s*(?<on>-?\d+)'
$hiveList = [System.Collections.Generic.List[string]]::new()
$pathList = [System.Collections.Generic.List[string]]::new()
$nameList = [System.Collections.Generic.List[string]]::new()
$onList = [System.Collections.Generic.List[long]]::new()
$idList = [System.Collections.Generic.List[string]]::new()
foreach ($file in Get-ChildItem -LiteralPath $services -File -Filter '*.cs') {
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($m in [regex]::Matches($text, $pattern)) {
        $idList.Add($m.Groups['id'].Value)
        $hiveList.Add($(if ($m.Groups['hive'].Value -eq 'LocalMachine') { 'HKLM' } else { 'HKCU' }))
        $pathList.Add(($m.Groups['path'].Value -replace '\\\\', '\'))
        $nameList.Add(($m.Groups['name'].Value -replace '\\\\', '\'))
        $onList.Add([long]$m.Groups['on'].Value)
    }
}
$hives = $hiveList.ToArray(); $paths = $pathList.ToArray()
$nameArr = $nameList.ToArray(); $on = $onList.ToArray()
Write-Output ('TABLE abi=0x{0:X8} rows={1} hives=HKLM+HKCU' -f [TweakDetectProbe]::spanky_native_version(), $paths.Length)

$managedBest = [double]::PositiveInfinity
$nativeBest = [double]::PositiveInfinity
$singleBest = [double]::PositiveInfinity
$managedText = $null
$nativeText = $null
$singleText = $null
for ($r = 0; $r -lt $Repeats; $r++) {
    $m = [double]0; $n = [double]0; $s = [double]0
    $mt = [TweakDetectProbe]::Managed($hives, $paths, $nameArr, $on, [ref]$m)
    $st = [TweakDetectProbe]::ManagedSingle($hives, $paths, $nameArr, $on, [ref]$s)
    $nt = [TweakDetectProbe]::Native($hives, $paths, $nameArr, $on, [ref]$n)
    if ($null -eq $managedText) { $managedText = $mt; $nativeText = $nt; $singleText = $st }
    elseif ($mt -ne $managedText) { throw ('managed pass is not stable at row ' + $r) }
    elseif ($st -ne $singleText) { throw ('single-read pass is not stable at row ' + $r) }
    elseif ($nt -ne $nativeText) { throw ('native pass is not stable at row ' + $r) }
    if ($m -lt $managedBest) { $managedBest = $m }
    if ($s -lt $singleBest) { $singleBest = $s }
    if ($n -lt $nativeBest) { $nativeBest = $n }
}

# The single-read shape must answer exactly what the two-query shape answers,
# otherwise dropping the kind query would silently change which tweaks the
# Debloater believes are applied.
$singleDiff = 0
for ($i = 0; $i -lt $paths.Length; $i++) {
    if ($managedText[$i] -ne $singleText[$i]) {
        $singleDiff++
        Write-Output ('SINGLE_DIFF id=' + $idList[$i] + ' path=' + $paths[$i] + ' name=' + $nameArr[$i] +
            ' twoQuery=' + $managedText[$i] + ' single=' + $singleText[$i])
    }
}

$diff = 0
$refused = 0
for ($i = 0; $i -lt $paths.Length; $i++) {
    if ($managedText[$i] -eq 'x') { continue }
    if ($nativeText[$i] -eq 'x') {
        $refused++
        Write-Output ('REFUSED id=' + $idList[$i] + ' path=' + $paths[$i] + ' name=' + $nameArr[$i])
        continue
    }
    if ($managedText[$i] -ne $nativeText[$i]) {
        $diff++
        Write-Output ('DIFF id=' + $idList[$i] + ' path=' + $paths[$i] + ' name=' + $nameArr[$i] +
            ' managed=' + $managedText[$i] + ' native=' + $nativeText[$i])
    }
}
$verdicts = @{}
foreach ($c in $managedText.ToCharArray()) { $k = [string]$c; $verdicts[$k] = 1 + $verdicts[$k] }
Write-Output ('VERDICTS applied1={0} notApplied0={1} absentA={2} notDwordN={3} managedUnopenableX={4}' -f `
    $verdicts['1'], $verdicts['0'], $verdicts['a'], $verdicts['n'], $verdicts['x'])
Write-Output ('TIMING rows={0} twoQueryMs={1:N3} singleReadMs={2:N3} nativeMs={3:N3} singleVsTwoQuery={4:N2}x nativeVsTwoQuery={5:N2}x repeats={6}' -f `
    $paths.Length, $managedBest, $singleBest, $nativeBest,
    ($managedBest / $singleBest), ($managedBest / $nativeBest), $Repeats)

if ($diff -eq 0 -and $refused -eq 0 -and $singleDiff -eq 0) { Write-Output 'PARITY_OK'; exit 0 }
Write-Output ('PARITY_FAILED differences=' + $diff + ' refused=' + $refused +
    ' singleReadDifferences=' + $singleDiff)
exit 1
