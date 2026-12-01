param([switch]$Quick)
$ErrorActionPreference = 'Stop'

# davka 17.173 takes the three text rules the Guru3D and NVIDIA driver paths run
# over strings they already hold: the digit tail that turns a WMI driver version
# into a display version, the base that turns a forum href into an absolute URL,
# and the four-field ordering behind IsNewer. Each rule is a constant of this
# application, so the export may only replace it where the two engines cannot
# disagree. A refusal is not a difference: it is the core abstaining so the
# caller keeps its managed pattern, and the ranges that abstain are printed per
# audit rather than assumed.
#
# The same run times both engines over the production shapes, because a codec
# port that cannot be measured is only an architectural change.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

public static class GpuVersionProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_normalize_nvidia_version_utf8(string raw, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_make_absolute_guru3d_utf8(string href, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_gpu_version_newer(int c0, int c1, int c2, int c3,
        int i0, int i1, int i2, int i3);

    // The managed rules, copied from GpuDriverService as they stand without the
    // native call in front of them.
    private static string ManagedNormalize(string raw)
    {
        string digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length < 5) return raw;
        string tail = digits.Substring(digits.Length - 5);
        return tail.Substring(0, 3) + "." + tail.Substring(3);
    }

    private static string ManagedAbsolute(string href)
    {
        if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return href;
        return "https://forums.guru3d.com" + (href.StartsWith("/") ? href : "/" + href);
    }

    // The facade only ever asks for the ordering of two versions that parsed, so
    // the probe compares that ordering and nothing else.
    private static bool? ManagedNewer(string candidate, string installed)
    {
        if (Version.TryParse(candidate, out Version c) && Version.TryParse(installed, out Version i))
            return c > i;
        return null;
    }

    private static readonly nint Scratch = Marshal.AllocHGlobal(1 << 20);
    private static readonly nuint ScratchCapacity = 1u << 20;

    private static string Read(Func<nint, nuint, nint> ask)
    {
        nint written = ask(Scratch, ScratchCapacity);
        if (written < 0) return null;
        byte[] bytes = new byte[written];
        if (written > 0) Marshal.Copy(Scratch, bytes, 0, (int)written);
        return Encoding.UTF8.GetString(bytes);
    }

    private static string NativeNormalize(string raw) =>
        Read((buffer, capacity) => spanky_normalize_nvidia_version_utf8(raw, buffer, capacity));
    private static string NativeAbsolute(string href) =>
        Read((buffer, capacity) => spanky_make_absolute_guru3d_utf8(href, buffer, capacity));

    // The managed facade refuses text carrying a NUL before it crosses, because
    // the ABI reads a NUL-terminated string; the probe mirrors that boundary.
    private static string NativeOf(Func<string, string> native, string input) =>
        input.IndexOf(char.MinValue) >= 0 ? null : native(input);

    private static long compared, differences, refusals, asciiRefusals;
    private static readonly List<string> failures = new List<string>();
    private static readonly List<string> auditLines = new List<string>();

    private static bool IsAscii(string text)
    {
        foreach (char unit in text) if (unit > (char)0x7F) return false;
        return true;
    }

    private static string Show(string text)
    {
        if (text is null) return "<refused>";
        var builder = new StringBuilder();
        foreach (char unit in text.Length > 90 ? text.Substring(0, 90) : text)
        {
            if (unit == '\n') builder.Append("+LF+");
            else if (unit == '\r') builder.Append("+CR+");
            else if (unit == '\t') builder.Append("+TAB+");
            else if (unit < (char)0x20 || unit > (char)0x7E)
                builder.Append("+U").Append(((int)unit).ToString("X4")).Append("+");
            else builder.Append(unit);
        }
        if (text.Length > 90) builder.Append("...");
        return builder.ToString();
    }

    private static string UnitRanges(List<int> units)
    {
        if (units.Count == 0) return "none";
        var parts = new List<string>();
        int start = units[0], previous = units[0];
        for (int index = 1; index <= units.Count; index++)
        {
            bool closed = index == units.Count || units[index] != previous + 1;
            if (closed)
            {
                parts.Add(start == previous
                    ? "0x" + start.ToString("X4")
                    : "0x" + start.ToString("X4") + "-0x" + previous.ToString("X4"));
                if (index < units.Count) { start = units[index]; previous = units[index]; }
            }
            else previous = units[index];
        }
        string joined = string.Join(",", parts);
        return joined.Length > 420 ? joined.Substring(0, 420) + "..." : joined;
    }

    private static int Stride(bool quick) => quick ? 71 : 1;

    private static void Audit(string name, Func<char, string> build,
        Func<string, string> managed, Func<string, string> native, bool quick)
    {
        var refusedUnits = new List<int>();
        long localCompared = 0, localDifferences = 0;
        int stride = Stride(quick);
        for (int unit = 1; unit <= 0xFFFF; unit++)
        {
            if (unit != 1 && unit % stride != 0) continue;
            string input = build((char)unit);
            string answer = NativeOf(native, input);
            if (answer is null)
            {
                refusedUnits.Add(unit);
                refusals++;
                if (IsAscii(input)) asciiRefusals++;
                continue;
            }
            localCompared++;
            compared++;
            string wanted = managed(input);
            if (answer == wanted) continue;
            localDifferences++;
            differences++;
            if (failures.Count < 12) failures.Add("DIFF " + name + " unit=0x" + unit.ToString("X4") +
                " input=" + Show(input) + " managed=" + Show(wanted) + " native=" + Show(answer));
        }
        auditLines.Add("AUDIT " + name + " stride=" + stride + " compared=" + localCompared +
            " refused=" + refusedUnits.Count + " differences=" + localDifferences +
            " refusedUnits=" + UnitRanges(refusedUnits));
    }

    private static void Check(string rule, string input, string wanted, Func<string, string> native)
    {
        string answer = NativeOf(native, input);
        if (answer is null)
        {
            refusals++;
            if (IsAscii(input)) asciiRefusals++;
            Console.WriteLine("  fallback " + rule + " input=" + Show(input));
            return;
        }
        compared++;
        if (answer == wanted) return;
        differences++;
        failures.Add("DIFF " + rule + " input=" + Show(input) +
            " managed=" + Show(wanted) + " native=" + Show(answer));
    }

    private static void CheckOrdering(string candidate, string installed)
    {
        bool? wanted = ManagedNewer(candidate, installed);
        if (wanted is null) return;
        Version c = new Version(candidate);
        Version i = new Version(installed);
        int verdict = spanky_gpu_version_newer(c.Major, c.Minor, c.Build, c.Revision,
            i.Major, i.Minor, i.Build, i.Revision);
        if (verdict is not 0 and not 1)
        {
            refusals++;
            return;
        }
        compared++;
        if ((verdict == 1) == wanted.Value) return;
        differences++;
        if (failures.Count < 24) failures.Add("DIFF ordering candidate=" + candidate +
            " installed=" + installed + " managed=" + wanted.Value + " native=" + (verdict == 1));
    }

    public static void Run(bool quick)
    {
        Console.WriteLine("PROBE_NATIVE_VERSION=0x" + spanky_native_version().ToString("X8"));

        // Every UTF-16 unit at each position where a rule makes its decision.
        Audit("normalize-digit-slot", unit => "31.0.15.51" + unit + "23",
            ManagedNormalize, NativeNormalize, quick);
        Audit("normalize-tail-edge", unit => "31.0.15.512" + unit,
            ManagedNormalize, NativeNormalize, quick);
        Audit("normalize-length-boundary", unit => "1234" + unit,
            ManagedNormalize, NativeNormalize, quick);
        Audit("normalize-leading-unit", unit => unit + "1.0.15.5123",
            ManagedNormalize, NativeNormalize, quick);
        Audit("guru3d-http-slot", unit => "h" + unit + "tp://host/x",
            ManagedAbsolute, NativeAbsolute, quick);
        Audit("guru3d-slash-slot", unit => "https:" + unit + "/host/x",
            ManagedAbsolute, NativeAbsolute, quick);
        Audit("guru3d-body-unit", unit => "/threads/rtx-5090.123456/post-7" + unit + "8",
            ManagedAbsolute, NativeAbsolute, quick);
        Audit("guru3d-relative-unit", unit => "threads" + unit + "/post-1",
            ManagedAbsolute, NativeAbsolute, quick);

        // Shapes the production callers actually receive: DriverVersion from WMI,
        // the href the Exostenza regex captures, and the release strings.
        var versions = new List<string>
        {
            "31.0.15.5123", "30.0.15.1234", "27.21.14.5671", "31.0.15.5123.0",
            "552.22", "552.22.0.0", "?", "", "   ", "nvidia 552.22",
            "31.00.1500.5123", "1.2.3", "12345", "1234", "00005", "99999",
            "31.0.15.5123 ", " v31.0.15.5123 ", "31.0.15.5123+commit",
            "31.0.15.\u0663\u0661\u0662\u0663", "\u010Desky 552.22", "31.0.15.5123\u00004",
            "31.0.15.5123" + new string('4', 300), new string('4', 4096),
            "https://forums.guru3d.com/threads/x.1/post-1",
        };
        foreach (string input in versions)
            Check("normalize-shape", input, ManagedNormalize(input), NativeNormalize);

        var hrefs = new List<string>
        {
            "/threads/nvidia-geforce-rtx-5090-driver-download.441123/post-15678901",
            "threads/nvidia-geforce-rtx-5090-driver-download.441123/post-15678901",
            "/post-1", "post-1", "", "   ", "/",
            "http://forums.guru3d.com/x", "https://forums.guru3d.com/x",
            "HTTP://host", "HtTpS://host/x", "httpx://host", "http", "htt", "http://",
            "ftp://host/x", "//host/x", "?a=post-1", "#post-1",
            "/threads/rtx" + new string('5', 400) + ".1/post-2",
            new string('/', 4096), "/t\u0159/post-1", "/x\u0000/y",
        };
        foreach (string input in hrefs)
            Check("guru3d-shape", input, ManagedAbsolute(input), NativeAbsolute);

        var ordering = new List<string>
        {
            "552.22", "552.22.0", "552.22.0.0", "551.23", "31.0.15.5123", "30.0.15.1234",
            "1.0", "1.0.0", "1.0.0.0", "0.0.0.0", "0", "2", "10.20.30.40",
            "65535.65535.65535.65535", "65535.65535.65535.65534", "65536.0.0.0",
            "1.2.3.4", "1.2.3.5", "1.2.4.0", "1.3.0.0", "2.0.0.0", "1.0.1.0", "1.0.0.1",
        };
        long orderingStart = compared;
        foreach (string candidate in ordering)
            foreach (string installed in ordering)
                CheckOrdering(candidate, installed);
        auditLines.Add("AUDIT ordering-pairs compared=" + (compared - orderingStart) +
            " shapes=" + ordering.Count);

        foreach (string line in auditLines) Console.WriteLine(line);
        Console.WriteLine("CODEC totals compared=" + compared + " differences=" + differences +
            " refused=" + refusals + " refusedAscii=" + asciiRefusals +
            " productionShapes=" + versions.Count + "+" + hrefs.Count);

        const int rounds = 4000;
        var families = new List<(string Name, List<string> Inputs,
            Func<string, string> Managed, Func<string, string> Native)>
        {
            ("normalize", versions, ManagedNormalize, NativeNormalize),
            ("guru3d", hrefs, ManagedAbsolute, NativeAbsolute),
        };
        foreach (var family in families)
        {
            for (int warm = 0; warm < 50; warm++)
                foreach (string input in family.Inputs)
                {
                    family.Managed(input);
                    NativeOf(family.Native, input);
                }
            var managedWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int round = 0; round < rounds; round++)
                foreach (string input in family.Inputs) family.Managed(input);
            managedWatch.Stop();
            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int round = 0; round < rounds; round++)
                foreach (string input in family.Inputs) NativeOf(family.Native, input);
            nativeWatch.Stop();
            long shapes = (long)rounds * family.Inputs.Count;
            double managedUs = managedWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
            double nativeUs = nativeWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
            Console.WriteLine("TIMING " + family.Name + " shapes=" + family.Inputs.Count +
                " rounds=" + rounds + " managed=" + managedUs.ToString("0.00") +
                "us native=" + nativeUs.ToString("0.00") + "us ratio=" +
                (managedUs / nativeUs).ToString("0.00") + "x");
        }

        // The facade parses both versions before it asks, so the timing compares
        // the ordering alone over pairs that actually parsed.
        var ordered = new List<(Version C, Version I)>();
        foreach (string candidate in ordering)
        {
            if (!Version.TryParse(candidate, out Version c)) continue;
            foreach (string installed in ordering)
                if (Version.TryParse(installed, out Version i)) ordered.Add((c, i));
        }
        for (int warm = 0; warm < 50; warm++)
            foreach (var pair in ordered)
            {
                bool _ = pair.C > pair.I;
                if (spanky_gpu_version_newer(pair.C.Major, pair.C.Minor, pair.C.Build, pair.C.Revision,
                    pair.I.Major, pair.I.Minor, pair.I.Build, pair.I.Revision) == 1) { }
            }
        long pairs = (long)rounds * ordered.Count;
        var tupleWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < rounds; round++)
            foreach (var pair in ordered)
                if (spanky_gpu_version_newer(pair.C.Major, pair.C.Minor, pair.C.Build, pair.C.Revision,
                    pair.I.Major, pair.I.Minor, pair.I.Build, pair.I.Revision) == 1) { }
        tupleWatch.Stop();
        var versionWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < rounds; round++)
            foreach (var pair in ordered)
                if (pair.C > pair.I) { }
        versionWatch.Stop();
        double tupleUs = tupleWatch.Elapsed.TotalMilliseconds * 1000 / pairs;
        double versionUs = versionWatch.Elapsed.TotalMilliseconds * 1000 / pairs;
        Console.WriteLine("TIMING ordering pairs=" + pairs + " managed=" +
            versionUs.ToString("0.00") + "us native=" + tupleUs.ToString("0.00") +
            "us ratio=" + (versionUs / tupleUs).ToString("0.00") + "x");

        if (failures.Count != 0)
        {
            foreach (string failure in failures.Take(24)) Console.WriteLine(failure);
            Console.WriteLine("GPU_VERSION_PARITY_FAILED " + failures.Count);
        }
        else Console.WriteLine("GPU_VERSION_PARITY_OK");
    }
}
"@

$sw = [Diagnostics.Stopwatch]::StartNew()
[GpuVersionProbe]::Run($Quick.IsPresent)
$sw.Stop()
Write-Host ("PROBE_ELAPSED_MS=" + [Math]::Round($sw.Elapsed.TotalMilliseconds))
