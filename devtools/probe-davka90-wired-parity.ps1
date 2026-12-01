param([int]$Rounds = 3)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = Join-Path $root 'src\SpankyhoOptimizer\bin\Release\net11.0-windows10.0.26100.0\win-x64\SpankyhoOptimizer.Core.dll'
if (-not (Test-Path $coreDll)) { $coreDll = Join-Path $root 'src\SpankyhoOptimizer\bin\Debug\net11.0-windows10.0.26100.0\win-x64\SpankyhoOptimizer.Core.dll' }
if (-not (Test-Path $coreDll)) { throw "CHYBI CORE DLL: $coreDll" }

# ---- ActiveNames: production method versus BCL reference ----
Add-Type -Language CSharp -ReferencedAssemblies @('netstandard','System.Runtime','System.Private.CoreLib','System.Collections','System.Runtime.Extensions','System.Net.NetworkInformation') @"
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Net.NetworkInformation;
public static class WiredCheck
{
    public static Assembly Core;
    public static List<string> BclUp()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            if (nic.OperationalStatus == OperationalStatus.Up) set.Add(nic.Name);
        var list = new List<string>(set);
        list.Sort(StringComparer.Ordinal);
        return list;
    }
    public static List<string> ProductionActiveNames(out string error)
    {
        error = null;
        try
        {
            Type t = Core.GetType("SpankyhoOptimizer.Services.NativeNetworkBindingRepairService", true);
            MethodInfo mi = t.GetMethod("ActiveNames", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (mi == null) { error = "ActiveNames nenalezena"; return null; }
            var raw = mi.Invoke(null, null);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in (System.Collections.IEnumerable)raw) seen.Add((string)o);
            var list = new List<string>(seen);
            list.Sort(StringComparer.Ordinal);
            return list;
        }
        catch (Exception ex) { error = ex.GetBaseException().Message; return null; }
    }
}
"@
[WiredCheck]::Core = [System.Reflection.Assembly]::LoadFrom($coreDll)

$bcl = [WiredCheck]::BclUp()
$err = ''
$prod = [WiredCheck]::ProductionActiveNames([ref]$err)
if ($null -eq $prod) { Write-Output ("ADAPTER probe selhal: " + $err) }
else
{
    $same = ($bcl.Count -eq $prod.Count)
    if ($same) { for ($i = 0; $i -lt $bcl.Count; $i++) { if ($bcl[$i] -cne $prod[$i]) { $same = $false; break } } }
    $missing = @($bcl | Where-Object { $prod -notcontains $_ })
    $extra = @($prod | Where-Object { $bcl -notcontains $_ })
    Write-Output ("ADAPTER bcl=" + $bcl.Count + " production=" + $prod.Count +
        " shoda=" + $same + " chybi=" + ($missing -join '|') + " navic=" + ($extra -join '|'))
}

# ---- Journal trim: exact production composition on a copy, never the live file ----
$live = Join-Path $env:ProgramData 'SpankyhoOptimizer\operation-journal.jsonl'
if (-not (Test-Path $live)) { $live = Join-Path $env:LOCALAPPDATA 'SpankyhoOptimizer\operation-journal.jsonl' }
$work = Join-Path $env:LOCALAPPDATA 'Temp\spanky-davka90'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$copy = Join-Path $work 'journal-parity.jsonl'
$copied = $false
if (Test-Path $live)
{
    try { Copy-Item -LiteralPath $live -Destination $copy -Force -ErrorAction Stop; $copied = $true } catch { $copied = $false }
}
if (-not $copied)
{
    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt 23000; $i++) { [void]$sb.Append('{"Time":"2026-12-01T10:00:00+01:00","Id":"x').Append($i).Append('","Area":"A","Action":"B","Target":"C","State":"Done","Detail":null}').Append("`r`n") }
    [IO.File]::WriteAllText($copy, $sb.ToString())
}
$bytes = (Get-Item -LiteralPath $copy).Length

Add-Type -Language CSharp -ReferencedAssemblies @('netstandard','System.Runtime','System.Private.CoreLib','System.Collections','System.Runtime.Extensions','System.Linq','System.Runtime.InteropServices') @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
public static class TrimCheck
{
    public static Assembly Core;
    static Type Facade;
    static readonly object[] Args = new object[4];
    static bool Native(string path, int keep, out string[] lines, out long us)
    {
        lines = null; us = 0;
        if (Facade == null)
        {
            Facade = Core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
            if (Facade == null) return false;
        }
        MethodInfo mi = Facade.GetMethod("TryReadJournalTail",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (mi == null) return false;
        Args[0] = path; Args[1] = keep; Args[2] = default(System.Threading.CancellationToken); Args[3] = null;
        Stopwatch sw = Stopwatch.StartNew();
        bool ok = (bool)mi.Invoke(null, Args);
        sw.Stop();
        us = sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
        lines = (string[])Args[3];
        return ok && lines != null;
    }
    static string[] Managed(string path, int keep)
    {
        string[] all = File.ReadAllLines(path);
        return all.TakeLast(keep).ToArray();
    }
    public static void Run(string path, int rounds, out long managedUs, out long nativeUs,
        out bool identical, out int diffs, out int lines)
    {
        const int keep = 2500;
        managedUs = 0; nativeUs = 0; identical = false; diffs = 0; lines = 0;
        string[] refArr = Managed(path, keep);
        string refText = string.Join(Environment.NewLine, refArr) + Environment.NewLine;
        long refLen = Encoding.UTF8.GetByteCount(refText);
        for (int r = 0; r < rounds; r++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            string[] m = Managed(path, keep);
            sw.Stop();
            managedUs += sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
            string[] n;
            long nus;
            if (!Native(path, keep, out n, out nus)) { diffs = -1; return; }
            nativeUs += nus;
            string natText = string.Join(Environment.NewLine, n) + Environment.NewLine;
            long natLen = Encoding.UTF8.GetByteCount(natText);
            if (natLen != refLen) { diffs++; }
            int min = Math.Min(m.Length, n.Length);
            for (int i = 0; i < min; i++) if (!string.Equals(m[i], n[i], StringComparison.Ordinal)) diffs++;
            if (m.Length != n.Length || refArr.Length != n.Length) diffs++;
            lines = n.Length;
            identical = refLen == natLen && diffs == 0;
        }
        managedUs /= Math.Max(1, rounds); nativeUs /= Math.Max(1, rounds);
    }
}
"@
[TrimCheck]::Core = [System.Reflection.Assembly]::LoadFrom($coreDll)
$managedUs = 0L; $nativeUs = 0L; $identical = $false; $diffs = 0; $lineCount = 0
[TrimCheck]::Run($copy, $Rounds, [ref]$managedUs, [ref]$nativeUs, [ref]$identical, [ref]$diffs, [ref]$lineCount)
Write-Output ("TRIM copyBytes=" + $bytes + " lines=" + $lineCount +
    " managedMs=" + ('{0:0.###}' -f ($managedUs / 1000.0)) +
    " nativeMs=" + ('{0:0.###}' -f ($nativeUs / 1000.0)) +
    " speedup=" + ('{0:0.00}' -f ([double]$managedUs / [math]::Max(1.0, [double]$nativeUs))) +
    " identical=" + $identical + " diffs=" + $diffs)
Remove-Item -LiteralPath $copy -Force -ErrorAction SilentlyContinue
