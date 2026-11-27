param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Rounds = 12
)
$ErrorActionPreference = 'Stop'
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$source = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

public static class TcpGlobalProbe
{
    [DllImport("__DLL__", EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int native_version();

    [DllImport("__DLL__", EntryPoint = "spanky_get_tcp_global_state", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_state(IntPtr rss, IntPtr autoTuning, IntPtr ecn);

    [DllImport("__DLL__", EntryPoint = "spanky_get_tcp_global_state", CallingConvention = CallingConvention.Cdecl)]
    private static extern int state(out int rss, out int autoTuning, out int ecn);

    private static readonly string Netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");

    public static string Run(int rounds)
    {
        int abi = native_version();
        if (abi < 0x000D6D00)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        int guards = RawGuards();
        for (int i = 0; i < 3; i++)
        {
            ReadTool();
            ReadNative();
        }

        var toolMs = new List<double>(rounds);
        var nativeMs = new List<double>(rounds);
        var toolAlloc = new List<long>(rounds);
        var nativeAlloc = new List<long>(rounds);
        int pairs = 0;
        for (int round = 0; round < rounds; round++)
        {
            if ((round & 1) == 0)
            {
                Measure(true, toolMs, toolAlloc);
                Measure(false, nativeMs, nativeAlloc);
            }
            else
            {
                Measure(false, nativeMs, nativeAlloc);
                Measure(true, toolMs, toolAlloc);
            }
            var expected = ReadTool();
            var actual = ReadNative();
            if (expected.Item1 != actual.Item1 || expected.Item2 != actual.Item2 || expected.Item3 != actual.Item3)
                throw new InvalidOperationException($"TCP state mismatch: tool=({expected.Item1},{expected.Item2},{expected.Item3}) native=({actual.Item1},{actual.Item2},{actual.Item3}).");
            pairs++;
        }

        double toolMedian = Median(toolMs);
        double nativeMedian = Median(nativeMs);
        return FormattableString.Invariant($"TCP_GLOBAL_NATIVE_OK abi=0x{abi:X8} pairs={pairs} diffs=0 guards={guards} toolMedianMs={toolMedian:F3} nativeMedianMs={nativeMedian:F3} speedup={toolMedian / nativeMedian:F2} toolAllocBytes={Median(toolAlloc):F0} nativeAllocBytes={Median(nativeAlloc):F0}");
    }

    private static void Measure(bool tool, List<double> times, List<long> allocations)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        if (tool) ReadTool(); else ReadNative();
        times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        allocations.Add(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
    }

    private static double Median(List<long> values) => Median(values.Select(value => (double)value).ToList());

    private static Tuple<int, int, int> ReadNative()
    {
        int rss = -1, auto = -1, ecn = -1;
        if (state(out rss, out auto, out ecn) != 0)
            throw new InvalidOperationException($"Native TCP read failed: ({rss},{auto},{ecn}).");
        if (rss is < 0 or > 1 || auto is < 0 or > 4 || ecn is < 0 or > 1)
            throw new InvalidOperationException($"Native TCP range invalid: ({rss},{auto},{ecn}).");
        return Tuple.Create(rss, auto, ecn);
    }

    private static Tuple<int, int, int> ReadTool()
    {
        var info = new ProcessStartInfo(Netsh)
        {
            Arguments = "int tcp show global",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(info) ?? throw new InvalidOperationException("netsh did not start.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"netsh failed ({process.ExitCode}): {error}");

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            string key = line.Substring(0, colon).Trim();
            string raw = line.Substring(colon + 1).Trim();
            int space = raw.IndexOf(' ');
            values[key] = space > 0 ? raw.Substring(0, space) : raw;
        }
        values.TryGetValue("Receive-Side Scaling State", out string rssText);
        values.TryGetValue("Receive Window Auto-Tuning Level", out string autoText);
        values.TryGetValue("ECN Capability", out string ecnText);
        int rss = rssText == "enabled" ? 1 : rssText == "disabled" ? 0 : -1;
        int auto = autoText switch
        {
            "disabled" => 0,
            "highlyrestricted" => 1,
            "restricted" => 2,
            "normal" => 3,
            "experimental" => 4,
            _ => -1
        };
        int ecn = ecnText == "enabled" ? 1 : ecnText == "disabled" ? 0 : -1;
        if (rss < 0 || auto < 0 || ecn < 0)
            throw new InvalidOperationException($"netsh TCP parse failed: rss={rssText} auto={autoText} ecn={ecnText}");
        return Tuple.Create(rss, auto, ecn);
    }

    private static int RawGuards()
    {
        IntPtr rss = Marshal.AllocHGlobal(4);
        IntPtr auto = Marshal.AllocHGlobal(4);
        IntPtr ecn = Marshal.AllocHGlobal(4);
        try
        {
            int guards = 0;
            Require(raw_state(IntPtr.Zero, auto, ecn) == -1, "null rss"); guards++;
            Require(raw_state(rss, IntPtr.Zero, ecn) == -1, "null auto"); guards++;
            Require(raw_state(rss, auto, IntPtr.Zero) == -1, "null ecn"); guards++;
            Require(raw_state(IntPtr.Add(rss, 1), auto, ecn) == -1, "misaligned rss"); guards++;
            Require(raw_state(rss, IntPtr.Add(auto, 1), ecn) == -1, "misaligned auto"); guards++;
            Require(raw_state(rss, auto, IntPtr.Add(ecn, 1)) == -1, "misaligned ecn"); guards++;
            Require(raw_state(rss, auto, ecn) == 0, "valid outputs"); guards++;
            return guards;
        }
        finally
        {
            Marshal.FreeHGlobal(ecn);
            Marshal.FreeHGlobal(auto);
            Marshal.FreeHGlobal(rss);
        }
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"TCP raw guard failed: {label}.");
    }
}
'@
$source = $source.Replace('__DLL__', $nativePath.Replace('\', '\\').Replace('"', '""'))
Add-Type -TypeDefinition $source -Language CSharp
[TcpGlobalProbe]::Run($Rounds)
