param([int]$Rounds = 5)
$ErrorActionPreference = 'Stop'

# Měří, co davvero stojí obohazený výčet naplánovaných úloh, a zda lze
# Enabled odečíst ze stejné XML odpovědi (tedy ušetřit jedno RPC na úlohu).
# Sonada je čistě čtecí: volá jen GetTasks, get_Path, get_Enabled, get_Xml.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
#nullable enable
#pragma warning disable CS8600, CS8602, CS8604, CS8625
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class TaskEnabledProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint spanky_get_task_inventory_utf8(int enrich, nint cancel, nint buffer, nuint capacity);

    public sealed class Row
    {
        public string Path = string.Empty;
        public bool EnabledProperty;
        public bool? EnabledFromXml;
        public long PathNs, EnabledNs, XmlNs;
        public int XmlChars;
        public string Error = string.Empty;
    }

    public static string NativeInventory(int enrich, int repeats, out long bestMs, out int rows)
    {
        bestMs = long.MaxValue;
        string payload = string.Empty;
        rows = 0;
        nint buffer = IntPtr.Zero;
        nuint capacity = 0;
        try
        {
            nint need = spanky_get_task_inventory_utf8(enrich, IntPtr.Zero, IntPtr.Zero, 0);
            if (need >= 0) return "sizing-vratil-" + need;
            capacity = (nuint)(-(long)need);
            buffer = Marshal.AllocHGlobal((int)capacity);
            for (int r = 0; r < repeats; r++)
            {
                var sw = Stopwatch.StartNew();
                nint written = spanky_get_task_inventory_utf8(enrich, IntPtr.Zero, buffer, capacity);
                sw.Stop();
                if (written < 0) return "read-vratil-" + written;
                if (sw.ElapsedMilliseconds < bestMs) bestMs = sw.ElapsedMilliseconds;
                byte[] bytes = new byte[(int)written];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                payload = Encoding.UTF8.GetString(bytes);
            }
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        }
        foreach (string line in payload.Split('\n'))
            if (line.Length > 0) rows++;
        return payload;
    }

    // Vlastní MTA vlákno, aby CoInitializeEx mělo vlastní apartment a srovnání
    // tří volání probíhalo přes tutéž IDispatch cestu.
    public static readonly List<Row> Rows = new();

    public static string Walk()
    {
        string error = string.Empty;
        Thread worker = new(() =>
        {
            int hr = CoInitializeEx(IntPtr.Zero, COINIT_MULTITHREADED);
            try
            {
                Type svcType = Type.GetTypeFromProgID("Schedule.Service")
                    ?? throw new InvalidOperationException("Schedule.Service chybí");
                object service = Activator.CreateInstance(svcType)!;
                Invoke(service, "Connect", null);
                object root = Invoke(service, "GetFolder", new object[] { "\\" })!;
                VisitFolder(root, Rows, 0, ref error);
            }
            catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
            finally { if (hr >= 0) CoUninitialize(); }
        });
        worker.SetApartmentState(ApartmentState.Unknown);
        worker.IsBackground = false;
        worker.Start();
        worker.Join();
        return error;
    }

    private static void VisitFolder(object folder, List<Row> rows, int depth, ref string error)
    {
        if (depth > 12 || rows.Count >= 900) return;
        System.Collections.IEnumerable tasks;
        try { tasks = (System.Collections.IEnumerable)Invoke(folder, "GetTasks", new object[] { 1 })!; }
        catch (Exception ex) { error = "gettasks:" + ex.Message; return; }
        Visit(tasks, rows, ref error);
        System.Collections.IEnumerable children;
        try { children = (System.Collections.IEnumerable)Invoke(folder, "GetFolders", new object[] { 0 })!; }
        catch (Exception ex) { error += " getfolders:" + ex.Message; return; }
        foreach (object child in children)
            VisitFolder(child, rows, depth + 1, ref error);
    }

    private static void Visit(System.Collections.IEnumerable tasks, List<Row> rows, ref string error)
    {
        foreach (object task in tasks)
        {
            if (rows.Count >= 900) return;            var row = new Row();
            var sw = Stopwatch.StartNew();
            try { row.Path = (string)Invoke(task, "Path", null)!; }
            catch (Exception ex) { row.Error = "path:" + ex.Message; }
            sw.Stop();
            row.PathNs = sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
            sw.Restart();
            try { row.EnabledProperty = Convert.ToBoolean(Invoke(task, "Enabled", null)!); }
            catch (Exception ex) { row.Error += " enabled:" + ex.Message; }
            sw.Stop();
            row.EnabledNs = sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
            sw.Restart();
            string? xml = null;
            try { xml = (string?)Invoke(task, "Xml", null); }
            catch (Exception ex) { row.Error += " xml:" + ex.Message; }
            sw.Stop();
            row.XmlNs = sw.ElapsedTicks * 1000000L / Stopwatch.Frequency;
            if (xml != null)
            {
                row.XmlChars = xml.Length;
                row.EnabledFromXml = ReadEnabled(xml);
            }
            rows.Add(row);
        }
    }

    // Task Scheduler 1.0 XML: element Enabled chybí => povolená úloha.
    private static bool? ReadEnabled(string xml)
    {
        int settings = xml.IndexOf("<Settings", StringComparison.OrdinalIgnoreCase);
        if (settings < 0) return null;
        int enabled = xml.IndexOf("<Enabled", StringComparison.OrdinalIgnoreCase);
        if (enabled < 0 || enabled < settings) return null;
        int close = xml.IndexOf('>', enabled);
        if (close < 0) return null;
        string body = xml.Substring(enabled, close - enabled + 1);
        int valueStart = body.IndexOf('>');
        int valueEnd = xml.IndexOf("</Enabled", enabled, StringComparison.OrdinalIgnoreCase);
        if (valueStart < 0 || valueEnd < 0) return null;
        string value = xml.Substring(enabled + valueStart + 1, valueEnd - (enabled + valueStart + 1)).Trim();
        if (value.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (value.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }

    private static object? Invoke(object target, string name, object?[]? args) =>
        target.GetType().InvokeMember(name, BindingFlags.GetProperty | BindingFlags.InvokeMethod,
            null, target, args);

    private const int COINIT_MULTITHREADED = 0;

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, int dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
"@

$version = [TaskEnabledProbe]::spanky_native_version()
Write-Host ("ABI 0x{0:X8}" -f $version)

$bestPlain = [Int64]::MaxValue; $bestRich = [Int64]::MaxValue
$richPayload = ''
for ($i = 0; $i -lt $Rounds; $i++) {
    $plainMs = 0L; $plainRows = 0
    [TaskEnabledProbe]::NativeInventory(0, 3, [ref]$plainMs, [ref]$plainRows) | Out-Null
    $richMs = 0L; $richRowCount = 0
    $rich = [TaskEnabledProbe]::NativeInventory(1, 3, [ref]$richMs, [ref]$richRowCount)
    if ($i -eq 0) { $richPayload = $rich }
    if ($plainMs -lt $bestPlain) { $bestPlain = $plainMs }
    if ($richMs -lt $bestRich) { $bestRich = $richMs }
}
$rowsBefore = [TaskEnabledProbe]::Rows.Count
$err = [TaskEnabledProbe]::Walk()
$rows = [TaskEnabledProbe]::Rows
if ($err) { Write-Host "COM walk chyba: $err" }

function Stat($values) {
    $sorted = @($values | Sort-Object)
    if ($sorted.Count -eq 0) { return '0' }
    '{0:N3}' -f $sorted[[Math]::Floor($sorted.Count * 0.5)]
}

$pathNs = @($rows | ForEach-Object { $_.PathNs })
$enabledNs = @($rows | ForEach-Object { $_.EnabledNs })
$xmlNs = @($rows | ForEach-Object { $_.XmlNs })
$xmlChars = @($rows | ForEach-Object { $_.XmlChars })

Write-Host ("úloh: {0}" -f $rows.Count)
Write-Host ("export enrich=0 : {0} ms" -f $bestPlain)
Write-Host ("export enrich=1 : {0} ms" -f $bestRich)
Write-Host ("rozdíl (XML)    : {0} ms" -f ($bestRich - $bestPlain))
Write-Host ("p50 get_Path    : {0} us" -f (Stat $pathNs))
Write-Host ("p50 get_Enabled : {0} us" -f (Stat $enabledNs))
Write-Host ("p50 get_Xml     : {0} us" -f (Stat $xmlNs))
Write-Host ("p50 znaků XML   : {0}" -f (Stat $xmlChars))
$sumEnabled = 0.0
foreach ($v in $enabledNs) { $sumEnabled += $v }
Write-Host ("součet get_Enabled přes {0} úloh: {1:N1} ms" -f $enabledNs.Count, ($sumEnabled / 1000))

$comparable = @($rows | Where-Object { $_.EnabledFromXml -ne $null })
$diff = @($rows | Where-Object { $_.EnabledFromXml -ne $null -and $_.EnabledFromXml -ne $_.EnabledProperty })
$unknown = @($rows | Where-Object { $_.EnabledFromXml -eq $null })
Write-Host ("Enabled parita   : {0}/{1} shoda, {2} rozdílů, {3} bez hodnoty v XML" -f `
    ($comparable.Count - $diff.Count), $comparable.Count, $diff.Count, $unknown.Count)
foreach ($d in ($diff | Select-Object -First 6)) {
    Write-Host ("  ROZDIL {0}: property={1} xml={2}" -f $d.Path, $d.EnabledProperty, $d.EnabledFromXml)
}
$richRows = @($richPayload -split "`n" | Where-Object { $_.Length -gt 0 })
Write-Host ("řádků exportu   : {0}" -f $richRows.Count)
if ($richRows.Count -gt 0) { Write-Host ("vzor řádku      : " + ($richRows[0] -replace "`t", '|')) }
