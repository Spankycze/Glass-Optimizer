param([switch]$Quick)
$ErrorActionPreference = 'Stop'

# davka 93 answered the text questions that were left over once the codecs moved:
# the NTFS TRIM digit and the fsutil digit runs, and the three fields of a
# /setacvalueindex argument the app wrote for powercfg. The first of them needed a
# word boundary, so the core now carries the runtime's own word-class table and
# the probe asks the runtime about every UTF-16 unit through it.
#
# davka 94 retired two of those rules. They read the volume and the registry digit
# out of `fsutil 8dot3name query C:` and labelled the volume digit with the
# meaning of the system policy, so on a machine whose policy disables 8.3 names on
# all volumes the app reported "Enabled on all volumes" while the tool's own
# sentence one line lower said DISABLED. The caller quotes that sentence now,
# which is pure managed text work and stays managed. The two retired numbers are
# still asked for here, once each, to prove the core abstains on them. The query
# itself stays a process read: an elevated process opens MountedDevices and finds
# no subkey under \DosDevices\C: where a per-volume setting could live, and the
# tool costs 12 ms on a warm volume against 344 ms on a cold one.
#
# A fifth candidate, the version a PowerShell module manifest declares, was
# measured during this batch and then dropped rather than ported: the rule has to
# prove every unit of the text readable before it answers, while the compiled
# pattern stops at the version line near the top. The manifests on this machine
# are 14 files and the two largest are 79 986 and 76 212 bytes, so that proof is
# the whole cost - 27,65 µs against 3,59 µs over the files as they really are.
#
# Every audit puts one unit where a rule makes its decision and runs both engines
# over the same text: the unit before the NTFS name and after its digit, each unit
# in place of a label letter, in place of a separator, in place of a digit, and in
# place of the whitespace between fields. A refusal is not a difference - it is
# the core abstaining so the caller keeps its pattern - and the refused ranges are
# printed per audit, which is how the non-ASCII decimal digits and the unpaired
# surrogates stay visible instead of assumed.
#
# Text carrying a NUL abstains before it crosses, exactly as the facade decides,
# so the probe mirrors that guard rather than reporting a fictive difference.
#
# The same run times both engines over the production shapes, and then over text
# grown past them. The exports answer these questions for coverage, not for
# speed: on a line of tool output the two engines are within about a microsecond
# and a half of each other and neither wins reliably, while on a file the export
# loses outright, because it has to prove every unit of the whole text readable
# before it answers and a compiled pattern stops at the match it found. That is
# why the fifth candidate above was dropped.
$source = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class ToolCaptureProbe
{
    private const string Dll =
        @"V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll";

    private const uint CaptureTrim = 1;
    private const uint CaptureLastAccess = 2;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_read_tool_text_capture_utf8(
        string text, uint rule, nint buffer, nuint capacity);

    // The same export reached by pointer, so the managed string is read where it
    // already lies instead of being copied into unmanaged memory first.
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl,
        EntryPoint = "spanky_read_tool_text_capture_utf8")]
    public static extern nint spanky_read_tool_text_capture_pinned(
        nint text, uint rule, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_read_set_ac_value_args_utf8(
        string args, nint buffer, nuint capacity);

    // The managed rules, copied from the call sites these exports replace. Each
    // returns the text the capture group held, or an empty string for no match,
    // because what the caller does with the digits is its own.
    private static string ManagedTrim(string text)
    {
        var match = Regex.Match(text,
            @"\bNTFS\s+DisableDeleteNotify\s*=\s*([01])\b", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static Func<string, string> ManagedLabel(string pattern) => delegate (string text)
    {
        var match = Regex.Match(text, pattern, RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : string.Empty;
    };

    private static string ManagedAcValue(string args)
    {
        var match = Regex.Match(args,
            @"^/setacvalueindex\s+\S+\s+(\S+)\s+(\S+)\s+(-?\d+)\s*$", RegexOptions.IgnoreCase);
        return match.Success
            ? match.Groups[1].Value + "\t" + match.Groups[2].Value + "\t" + match.Groups[3].Value + "\n"
            : string.Empty;
    }

    // The production reader hands over a buffer big enough for any answer, so a
    // negative return here is only ever the export's own refusal.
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

    private static string NativeCapture(string text, uint rule) =>
        Read((buffer, capacity) => spanky_read_tool_text_capture_utf8(text, rule, buffer, capacity));
    private static string NativeAcValue(string args) =>
        Read((buffer, capacity) => spanky_read_set_ac_value_args_utf8(args, buffer, capacity));

    // The facade refuses text with an embedded NUL before it crosses, because the
    // ABI reads a NUL-terminated string and would see less than the managed side.
    private static string NativeOf(Func<string, string> native, string input) =>
        input.Contains('\0') ? null : native(input);

    private static long compared, differences, refusals, asciiRefusals;
    private static long retiredChecks, retiredLoud;
    private static readonly List<string> failures = new List<string>();
    private static readonly List<string> auditLines = new List<string>();

    private static bool IsAscii(string text)
    {
        foreach (char unit in text) if (unit > (char)0x7E || unit < (char)0x20) return false;
        return true;
    }

    private static string Show(string text)
    {
        if (text is null) return "<refused>";
        var builder = new StringBuilder();
        foreach (char unit in text.Length > 90 ? text[..90] : text)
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
        return joined.Length > 420 ? joined[..420] + "..." : joined;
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

    private static void Check(string rule, string input, Func<string, string> managed, Func<string, string> native)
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
        string wanted = managed(input);
        if (answer == wanted) return;
        differences++;
        if (failures.Count < 12) failures.Add("DIFF " + rule + " input=" + Show(input) +
            " managed=" + Show(wanted) + " native=" + Show(answer));
    }

    private static void ShapeCorpus(bool quick)
    {
        // The fsutil shapes are the ones the service reads: English output, the
        // Czech wording that keeps the English keys, the ReFS-only answer, and the
        // smoke inputs the app asserts on its own.
        var trim = new List<string>
        {
            "NTFS DisableDeleteNotify = 0\r\nReFS DisableDeleteNotify = 1",
            "NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0",
            "ReFS DisableDeleteNotify = 0",
            "DisableDeleteNotify is set to 0 for NTFS\r\nDisableDeleteNotify is set to 1 for ReFS",
            "\u010Cesky: NTFS  DisableDeleteNotify  =  1 \r\n",
            "NTFS DisableDeleteNotify = 0\n\n",
            " text NTFS\t\tDisableDeleteNotify\t= 0 rest",
            "-NTFS DisableDeleteNotify=0",
            "NTFS DisableDeleteNotify = 12",
            "NTFS DisableDeleteNotify = 0x",
            "NTFS DisableDeleteNotify = 2",
            "ntfs disableDeleteNotify = 0",
        };
        foreach (string text in trim) Check("trim", text, ManagedTrim,
            input => NativeCapture(input, CaptureTrim));

        var lastAccess = new List<string>
        {
            "DisableLastAccess = 2",
            "DisableLastAccess: 2",
            "DisableLastAccess = 0x00000002",
            "\u0160iu disablelastaccess   =   3 \r\nDalsi radek",
            "DisableLastAccess = 99999999999999999999",
            "DisableLastAccess = ",
            "Info: DisableLastAccess = 1\r\n",
        };
        foreach (string text in lastAccess) Check("last-access", text,
            ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess));

        // The two digit rules over the 8.3 query are retired. The volume and
        // registry digits the tool prints are not the effective state - with the
        // policy at 1 the volume still reads 0 while creation is disabled - so
        // the caller now quotes the tool's own resolved sentence, which is pure
        // managed text work. What is proved here is the migration path: a caller
        // still asking the retired numbers gets no verdict at all and therefore
        // keeps its managed rule, exactly as an older facade does.
        string retired =
            "The volume state is: 0 (8dot3 name creation is ENABLED)\r\n" +
            "The registry state is: 1 (8dot3 name creation is DISABLED on all volumes)\r\n" +
            "\r\n" +
            "Based on the above settings, 8dot3 name creation is DISABLED on \"C:\"\r\n";
        foreach (uint retiredRule in new uint[] { 3u, 4u })
        {
            retiredChecks++;
            string answer = NativeCapture(retired, retiredRule);
            if (answer is not null)
            {
                retiredLoud++;
                failures.Add("RETIRED rule=" + retiredRule + " answered " + Show(answer));
            }
        }

        // The argument strings are the ones powercfg is handed: a GUID or a token
        // for each of the two settings, a value that may be negative, and trailing
        // whitespace or an extra token that must make the whole line abstain.
        var arguments = new List<string>
        {
            "/setacvalueindex 8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f SUB_PROCESSOR PROCTHROTTLEMIN 5",
            "/setacvalueindex 8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f 2a737441-1930-4402-8d77-b2bebba308a3 0853a681-27c8-4100-a2fd-82013e970683 1",
            "/SETACVALUEINDEX scheme SUB_DISK DISKIDLE 0",
            "/setacvalueindex scheme SUB_SLEEP HIBERNATEIDLE 0\r\n",
            "/setacvalueindex scheme SUB_VIDEO VIDEOIDLE 1200  ",
            "/setacvalueindex scheme cpu boost -1",
            "/setacvalueindex scheme cpu boost 99999999999999999999",
            "/setacvalueindex scheme cpu boost x",
            "/setacvalueindex scheme cpu 5",
            "/setacvalueindex scheme cpu boost 5 extra",
            "/setacvalueindex scheme cpu boost 5x",
            "/setdcvalueindex scheme cpu boost 5",
            "setacvalueindex scheme cpu boost 5",
            "/setacvalueindex  scheme\tcpu\tboost\t0 ",
        };
        foreach (string args in arguments) Check("ac-value", args, ManagedAcValue, NativeAcValue);
        foreach (string args in new List<string> { "/setacvalueindex scheme cpu b\u0130ost 0" })
            Check("ac-value-uncertain", args, ManagedAcValue, NativeAcValue);
        foreach (string args in new List<string> { "/setacvalueindex schem\u00E9 cpu boost 0" })
            Check("ac-value-accent", args, ManagedAcValue, NativeAcValue);
    }

    public static void Run(bool quick)
    {
        uint abi = spanky_native_version();
        Console.WriteLine("ABI=0x" + abi.ToString("X8") +
            (abi >= 0x000D3800 ? " ABI_OK" : " ABI_TOO_OLD"));
        ShapeCorpus(quick);

        // The word boundary the TRIM rule needs: one unit before the name and one
        // after the digit, so every unit the runtime counts as a word character is
        // asked at both sides of it.
        Audit("trim-before", unit => unit + "NTFS DisableDeleteNotify = 0",
            ManagedTrim, input => NativeCapture(input, CaptureTrim), quick);
        Audit("trim-after", unit => "NTFS DisableDeleteNotify = 0" + unit,
            ManagedTrim, input => NativeCapture(input, CaptureTrim), quick);
        Audit("trim-gap", unit => "NTFS" + unit + "DisableDeleteNotify = 0",
            ManagedTrim, input => NativeCapture(input, CaptureTrim), quick);
        Audit("trim-separator", unit => "NTFS DisableDeleteNotify " + unit + " 0",
            ManagedTrim, input => NativeCapture(input, CaptureTrim), quick);
        Audit("trim-digit", unit => "NTFS DisableDeleteNotify = " + unit,
            ManagedTrim, input => NativeCapture(input, CaptureTrim), quick);

        Audit("last-label", unit => "DisableL" + unit + "stAccess = 7",
            ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess), quick);
        Audit("last-separator", unit => "DisableLastAccess " + unit + " 7",
            ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess), quick);
        Audit("last-gap", unit => "DisableLastAccess = " + unit + "7",
            ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess), quick);
        Audit("last-digit", unit => "DisableLastAccess = " + unit,
            ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess), quick);

        Audit("ac-verb", unit => "/" + unit + "etacvalueindex s g v 5",
            ManagedAcValue, NativeAcValue, quick);
        Audit("ac-gap", unit => "/setacvalueindex s" + unit + "g v 5",
            ManagedAcValue, NativeAcValue, quick);
        Audit("ac-value-sign", unit => "/setacvalueindex s g v " + unit + "5",
            ManagedAcValue, NativeAcValue, quick);
        Audit("ac-trailer", unit => "/setacvalueindex s g v 5" + unit,
            ManagedAcValue, NativeAcValue, quick);

        foreach (string line in auditLines) Console.WriteLine(line);
        Console.WriteLine("TOOL_CAPTURE totals compared=" + compared +
            " differences=" + differences + " refused=" + refusals +
            " refusedAscii=" + asciiRefusals +
            " retiredRules=" + retiredChecks + " stillAnswering=" + retiredLoud);
        if (failures.Count != 0)
        {
            foreach (string failure in failures.Take(20)) Console.WriteLine(failure);
            Console.WriteLine("TOOL_CAPTURE_PARITY_FAILED " + failures.Count);
            return;
        }
        Console.WriteLine("TOOL_CAPTURE_PARITY_OK");
        TimeRules();
    }

    private static void TimeOne(string name, List<string> inputs,
        Func<string, string> managed, Func<string, string> native)
    {
        int rounds = inputs.Any(text => text.Length > 4 * 1024) ? 40 : 4000;
        for (int warm = 0; warm < 25; warm++)
            foreach (string input in inputs) { managed(input); NativeOf(native, input); }
        var managedWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < rounds; round++)
            foreach (string input in inputs) managed(input);
        managedWatch.Stop();
        var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int round = 0; round < rounds; round++)
            foreach (string input in inputs) NativeOf(native, input);
        nativeWatch.Stop();
        long shapes = (long)rounds * inputs.Count;
        double managedMicroseconds = managedWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
        double nativeMicroseconds = nativeWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
        Console.WriteLine("TIMING " + name + " shapes=" + inputs.Count + " rounds=" + rounds +
            " units=" + (long)(inputs.Sum(text => (double)text.Length) / inputs.Count) +
            " managed=" + managedMicroseconds.ToString("0.00") + "us native=" +
            nativeMicroseconds.ToString("0.00") + "us ratio=" +
            (managedMicroseconds / nativeMicroseconds).ToString("0.00") + "x");
    }

    private static void TimeRules()
    {
        var trim = new List<string>
        {
            "NTFS DisableDeleteNotify = 0\r\nReFS DisableDeleteNotify = 1",
            "NTFS DisableDeleteNotify = 1\r\nReFS DisableDeleteNotify = 0",
            "ReFS DisableDeleteNotify = 0",
        };
        TimeOne("trim", trim, ManagedTrim, input => NativeCapture(input, CaptureTrim));
        TimeOne("last-access", new List<string>
        {
            "DisableLastAccess = 2",
            "DisableLastAccess: 2",
            "DisableLastAccess = 0x00000002",
        }, ManagedLabel(@"DisableLastAccess\s*=\s*(\d+)"),
            input => NativeCapture(input, CaptureLastAccess));
        var arguments = new List<string>
        {
            "/setacvalueindex 8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f SUB_PROCESSOR PROCTHROTTLEMIN 5",
            "/setacvalueindex 8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f SUB_SLEEP HIBERNATEIDLE 0",
            "/setacvalueindex 8a7a0e5c-1a2b-3c4d-5e6f-7a8b9c0d1e2f 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 0",
        };
        TimeOne("ac-value", arguments, ManagedAcValue, NativeAcValue);
        var matched = new List<string> { "/setacvalueindex scheme cpu boost 5" };
        var absent = new List<string>
        {
            "/setdcvalueindex scheme cpu boost 5",
            "powercfg /setacvalueindex scheme cpu boost 5",
        };
        TimeOne("ac-matched", matched, ManagedAcValue, NativeAcValue);
        TimeOne("ac-absent", absent, ManagedAcValue, NativeAcValue);
        TimeScaling();
    }

    // The same rule over text grown past any production shape, in the two ways
    // that matter for a port decision: filler only, where neither engine can stop
    // early, and a match on the first line, where the compiled pattern is done
    // while the export still has to prove every unit of the rest readable. The
    // pinned column is the only way to see how much of the time is the copy the
    // marshaler makes before the call.
    private static void TimeScaling()
    {
        var builder = new StringBuilder();
        for (int line = 0; line < 3000; line++) builder.Append("Key" + line + " = 'value'\r\n");
        string noise = builder.ToString();
        string matched = "NTFS DisableDeleteNotify = 0\r\n" + noise;
        foreach (int size in new List<int> { 200, 2_048, 20_480 })
        {
            if (size >= noise.Length) continue;
            Console.WriteLine("SCALE size=" + size);
            TimeOne("  filler", new List<string> { noise[..size] }, ManagedTrim,
                input => NativeCapture(input, CaptureTrim));
            TimeOne("  match-first", new List<string> { matched[..size] }, ManagedTrim,
                input => NativeCapture(input, CaptureTrim));
            TimeOne("  match-pinned", new List<string> { matched[..size] }, ManagedTrim,
                input => PinnedCapture(input, CaptureTrim));
        }
    }

    // Pinning the managed string instead of marshalling it shows what the copy the
    // marshaler makes costs: a .NET string already ends with a NUL, so the export
    // can read it where it lies.
    private static string PinnedCapture(string data, uint rule)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            nint written = spanky_read_tool_text_capture_pinned(
                handle.AddrOfPinnedObject(), rule, Scratch, ScratchCapacity);
            if (written < 0) return null;
            byte[] bytes = new byte[written];
            if (written > 0) Marshal.Copy(Scratch, bytes, 0, (int)written);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            handle.Free();
        }
    }
}
'@

Add-Type -Language CSharp -TypeDefinition $source

$sw = [Diagnostics.Stopwatch]::StartNew()
[ToolCaptureProbe]::Run($Quick.IsPresent)
$sw.Stop()
Write-Host ("PROBE_ELAPSED_MS=" + [Math]::Round($sw.Elapsed.TotalMilliseconds))
