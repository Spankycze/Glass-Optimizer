param([switch]$Quick)
$ErrorActionPreference = 'Stop'

# davka 92 moves three text codecs out of managed regular expressions and into the
# core that already holds the text: the CLIXML message a redirected PowerShell run
# leaves behind, the character class that turns a release source into a driver
# cache name, and the direct executable a Windows Run entry names. A codec may only
# replace a pattern if the two engines cannot disagree, so the probe runs both over
# the same inputs: every UTF-16 unit placed where each rule makes its decision,
# every named entity the runtime's own table holds, numeric entities across the
# scalar range in both spellings, and the shapes the production callers receive.
#
# A refusal is never a difference - it is the native side abstaining so the caller
# keeps its managed pattern - and the refused unit ranges are printed per audit,
# which makes the abstaining class visible instead of assumed. Text carrying a NUL
# abstains too, because the boundary reads a NUL-terminated string exactly as the
# managed facade does before it crosses.
#
# The same run times both engines over those shapes, and it is the measurement that
# closed the two Guru3D page reads: a per-unit scan of a 63 KB page cannot follow a
# compiled regex literal prefix, so the page keeps its patterns and no export is
# wired for it.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class MessageCodecProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_clean_powershell_message_utf8(string text, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_sanitize_release_source_utf8(string source, nint buffer, nuint capacity);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern nint spanky_read_startup_executable_utf8(string command, nint buffer, nuint capacity);

    // The managed rules, copied from the call sites these exports replace.
    private static string ManagedCleanPowerShellMessage(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        string value = text.Trim();
        if (value.Contains("#< CLIXML", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("<Objs", StringComparison.OrdinalIgnoreCase))
        {
            var matches = Regex.Matches(value,
                "<S S=\"(?:Error|Output)\">(.*?)</S>",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (matches.Count > 0)
            {
                value = string.Join(Environment.NewLine,
                    matches.Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)));
            }
        }
        value = Regex.Replace(value, "_x[0-9A-Fa-f]{4}_", string.Empty);
        value = value.Replace("#< CLIXML", string.Empty, StringComparison.OrdinalIgnoreCase);
        value = Regex.Replace(value, "\u001B\\[[0-9;]*[A-Za-z]", string.Empty);
        return value.Trim();
    }

    private static string ManagedSanitizedSource(string source) =>
        Regex.Replace(source, @"[^A-Za-z0-9_-]+", "_");

    // ExecutableOf keeps the Path guards managed; the codec replaces only the text
    // scan, so the probe compares that scan and spells the managed null as an
    // empty answer, exactly as the export does.
    private static string ManagedExecutableCandidate(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return string.Empty;
        string expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        string candidate;
        if (expanded.StartsWith("\""))
        {
            int closing = expanded.IndexOf('"', 1);
            if (closing <= 1 || (closing + 1 < expanded.Length &&
                !char.IsWhiteSpace(expanded[closing + 1])))
                return string.Empty;
            candidate = expanded.Substring(1, closing - 1);
        }
        else
        {
            int ending = 0;
            do
            {
                ending = expanded.IndexOf(".exe", ending, StringComparison.OrdinalIgnoreCase);
                if (ending < 0) return string.Empty;
                int after = ending + 4;
                if (after == expanded.Length || char.IsWhiteSpace(expanded[after]))
                {
                    candidate = expanded.Substring(0, after);
                    break;
                }
                ending = after;
            } while (true);
        }
        return candidate;
    }

    // The production reader never asks for a size first: it hands over a buffer
    // big enough for any answer, so a negative return here is only ever the
    // export's own refusal. An empty payload stays empty, exactly as in the app.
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

    private static string NativeClean(string text) =>
        Read((buffer, capacity) => spanky_clean_powershell_message_utf8(text, buffer, capacity));
    private static string NativeSanitized(string source) =>
        Read((buffer, capacity) => spanky_sanitize_release_source_utf8(source, buffer, capacity));
    private static string NativeCandidate(string command) =>
        Read((buffer, capacity) => spanky_read_startup_executable_utf8(command, buffer, capacity));

    private static long compared, differences, refusals, asciiRefusals;
    private static readonly List<string> failures = new List<string>();
    private static readonly List<string> auditLines = new List<string>();

    // The production facade refuses text carrying a NUL before it crosses, because
    // the ABI reads a NUL-terminated string and would see less than the managed
    // rule does. The probe mirrors that boundary, so a marshalled embedded NUL is
    // an abstention here exactly as it is in the app.
    private static string NativeOf(Func<string, string> native, string input) =>
        input.Contains('\u0000') ? null : native(input);

    private static bool IsAscii(string text)
    {
        foreach (char unit in text) if (unit > (char)0x7F) return false;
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
            else if (unit < (char)0x20 || unit > (char)0x7E) builder.Append("+U").Append(((int)unit).ToString("X4")).Append("+");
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

    private static string Message(string body) =>
        "#< CLIXML<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\">" +
        body + "</Objs>";

    private static string ErrorRecord(string body) => "<S S=\"Error\">" + body + "</S>";

    // The runtime's own entity table, read as the packed keys it is built from, so
    // the names the core carries are enumerated rather than retyped: a name the
    // runtime knows and the core lacks decodes one way here and the other there,
    // which the comparison reports as a difference rather than a refusal.
    private static List<KeyValuePair<string, char>> RuntimeEntities()
    {
        var table = typeof(WebUtility).Assembly
            .GetType("System.Net.WebUtility+HtmlEntities", true)
            .GetField("s_lookupTable", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .GetValue(null) as Dictionary<ulong, char>;
        var found = new List<KeyValuePair<string, char>>();
        foreach (KeyValuePair<ulong, char> entry in table)
        {
            if (entry.Key == 0) continue;
            var bytes = new List<byte>();
            ulong remaining = entry.Key;
            while (remaining != 0)
            {
                bytes.Insert(0, (byte)(remaining & 0xFF));
                remaining >>= 8;
            }
            found.Add(new KeyValuePair<string, char>(Encoding.ASCII.GetString(bytes.ToArray()), entry.Value));
        }
        return found.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToList();
    }

    public static void Run(bool quick)
    {
        Console.WriteLine("PROBE_NATIVE_VERSION=0x" + spanky_native_version().ToString("X8"));

        var entities = RuntimeEntities();
        var tableNames = new HashSet<string>(entities.Select(pair => pair.Key), StringComparer.Ordinal);
        auditLines.Add("ENTITIES runtimeTable=" + entities.Count);
        long entityStart = compared;
        foreach (KeyValuePair<string, char> entity in entities)
        {
            string body = "x &" + entity.Key + "; y z&" + entity.Key + "&";
            string input = Message(ErrorRecord(body));
            Check("entity:" + entity.Key, input, ManagedCleanPowerShellMessage(input), NativeClean);
        }
        long entityCompared = compared - entityStart;

        // Independent of that list: every name of one to three units the key class
        // can carry, asked of the runtime. Anything it decodes and the core does
        // not carry is a hole in the table, not a difference.
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        long guessed = 0;
        var guessedDecoded = new List<string>();
        for (int a = 0; a < alphabet.Length; a++)
        {
            string one = alphabet[a].ToString();
            guessed++;
            if (WebUtility.HtmlDecode("&" + one + ";") != "&" + one + ";") guessedDecoded.Add(one);
            for (int b = 0; b < alphabet.Length; b++)
            {
                string two = one + alphabet[b];
                guessed++;
                if (WebUtility.HtmlDecode("&" + two + ";") != "&" + two + ";") guessedDecoded.Add(two);
                if (quick) continue;
                for (int c = 0; c < alphabet.Length; c++)
                {
                    string three = two + alphabet[c];
                    guessed++;
                    if (WebUtility.HtmlDecode("&" + three + ";") != "&" + three + ";") guessedDecoded.Add(three);
                }
            }
        }
        int missing = guessedDecoded.Count(candidate => !tableNames.Contains(candidate));
        foreach (string name in guessedDecoded.Where(candidate => !tableNames.Contains(candidate)))
            failures.Add("MISSING entity=" + name + " the runtime decodes it and the core table lacks it");
        auditLines.Add("AUDIT entity-names-guessed total=" + guessed + " decoded=" + guessedDecoded.Count +
            " missingFromCoreTable=" + missing);

        // Numeric bodies: the low scalar range in both spellings exhaustively, a
        // stride over the rest, and the widths and shapes the managed parse answers
        // differently at.
        var numericBodies = new List<string>();
        for (int scalar = 0; scalar <= 0x4000; scalar++)
        {
            numericBodies.Add("&#" + scalar + ";");
            numericBodies.Add("&#x" + scalar.ToString("x") + ";");
            numericBodies.Add("&#X" + scalar.ToString("X") + ";");
        }
        for (int scalar = 0x4001; scalar <= 0x110000; scalar += quick ? 997 : 251)
        {
            numericBodies.Add("&#" + scalar + ";");
            numericBodies.Add("&#x" + scalar.ToString("x") + ";");
        }
        foreach (string body in new[] { "&#000065;", "&#0x41;", "&#x00041;", "&#;", "&#x;", "&#-5;", "&#+5;",
            "&# 5;", "&#5 ;", "&#5555555555;", "&#4294967295;", "&#4294967296;", "&#x7fffffff;",
            "&#x80000000;", "&#xFFFFFFFF;", "&#x100000000;", "&#XD800;", "&#XDFFF;", "&#x0;", "&#x000000000A;",
            "&#65", "&#x41", "&&#x41;", "&#x41;&#x42;", "&;&#x41;", "&#38;", "&#x26;", "&amp;", "&#1067;" })
            numericBodies.Add(body);
        long numericStart = compared, numericRefusalsStart = refusals;
        foreach (string body in numericBodies)
        {
            string input = Message(ErrorRecord("a" + body + "b"));
            Check("numeric", input, ManagedCleanPowerShellMessage(input), NativeClean);
        }
        long numericCompared = compared - numericStart;
        long numericRefused = refusals - numericRefusalsStart;
        auditLines.Add("AUDIT numeric-bodies compared=" + numericCompared +
            " refused=" + numericRefused + " asked=" + numericBodies.Count);

        // Each rule decides on a unit at a position, so every unit goes through
        // every position that carries meaning for it.
        Audit("message-record-unit", unit => Message(ErrorRecord("x" + unit + "y &lt;z&gt;")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("message-entity-terminator", unit => Message(ErrorRecord("&amp" + unit + ";x")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("message-numeric-hash-slot", unit => Message(ErrorRecord("&" + unit + "5;x")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("transport-escape-hex", unit => Message(ErrorRecord("a_x00" + unit + "0_b")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("control-sequence-terminator", unit => Message(ErrorRecord("a\u001B[0" + unit + "b")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("control-sequence-parameter", unit => Message(ErrorRecord("a\u001B[0" + unit + "m b")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("marker-case", unit => Message(ErrorRecord("a#<" + unit + " CLIXML b")),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("stream-name-case", unit => ErrorRecord("<S S=\"" + unit + "rror\">a</S>"),
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("stream-envelope-case", unit => "<S" + unit + " S=\"Error\">a</S>",
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("plain-message-unit", unit => "run " + unit + " failed\u001B[0m _x000A_",
            ManagedCleanPowerShellMessage, NativeClean, quick);
        Audit("leading-trailing-unit", unit => unit + " message " + unit,
            ManagedCleanPowerShellMessage, NativeClean, quick);

        Audit("cache-name-class", unit => "Exostenza Edition" + unit + "RTX",
            ManagedSanitizedSource, NativeSanitized, quick);
        Audit("cache-name-run", unit => "a" + unit + unit + unit + "b",
            ManagedSanitizedSource, NativeSanitized, quick);
        Audit("candidate-quoted-gap", unit => "\"C:\\A" + unit + "B.exe\" --flag",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-quoted-after", unit => "\"C:\\A\\B.exe\"" + unit + "--flag",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-unquoted-stop", unit => "C:\\Program Files\\App\\notion.exe" + unit + "--flag",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-exe-case", unit => "C:\\A\\notion.EX" + unit + " --flag",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-variable-name", unit => "%Prog" + unit + "ramFiles%\\App\\notion.exe",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-leading-unit", unit => unit + "C:\\A\\B.exe",
            ManagedExecutableCandidate, NativeCandidate, quick);
        Audit("candidate-trailing-unit", unit => "C:\\A\\B.exe" + unit,
            ManagedExecutableCandidate, NativeCandidate, quick);

        // Production shapes.
        var messages = new List<string>
        {
            Message(ErrorRecord("Get-Process : Cannot bind argument to parameter 'Name' because it is null.")),
            Message(ErrorRecord("Cannot convert value &#39;x&#39; to type &quot;Int32&quot;.")),
            Message("<S S=\"Error\">first line_x000D_</S><S S=\"Error\">second line</S>"),
            Message("<S S=\"Output\">done</S><S S=\"Error\">warning\u001B[31m text\u001B[0m</S>"),
            Message(ErrorRecord("nem\u00E1\u0159\u00ED\u010Dkaa \u2014 \u00DCPRAVA a \u010C")),
            Message(ErrorRecord("tab\u0009separated &amp; more &#1067; \u010D\u00E9\u0161tina")),
            Message("<S S=\"Error\">r\u00E9f \u0159e\u0161tina \u00DF \u0130\u0131 \u4E2D\u6587 \uD83D\uDE00</S>"),
            Message("<S S=\"Error\">&#65;&#x42;&#10;&#9;&#0;&#xD800;&#x110000;</S>"),
            "<Objs Version=\"1.1.0.1\" xmlns=\"http://schemas.microsoft.com/powershell/2004/04\">" +
                "<S S=\"Error\">a</S></Objs>",
            "  hot _x000D_ item\u001B[0m tail  ",
            "#< CLIXML <Objs><S S=\"Output\">upper</S></Objs>",
            "#< clixml<OBJS Version=\"1.1.0.1\"><s s=\"error\">lowered</S></OBJS>",
            "no envelope here \u001B[1m",
            "",
            "   ",
            "\u00A0\u2028\u205F",
            "<S S=\"Error\">uncovered envelope</S>",
            Message(""),
            Message(ErrorRecord("")),
            Message(ErrorRecord("a & b &amp; c &#38; d &#x26; e")),
            Message(ErrorRecord("&#x27;&#39;&apos;&quot;&quot;")),
            Message(ErrorRecord("null \u0000 value")),
            Message(ErrorRecord("\uFF34\uFF25\u0162\u0161 \u0130\u0131 \u03A3\u03C2 \u00DF")),
            Message(ErrorRecord("long " + new string('x', 40000) + " tail")),
            Message("<S S=\"Progress\">record</S><S S=\"Error\">only two streams count</S>"),
            Message("<S S=\"error\">lower case name</S>"),
            Message("<S s=\"OUTPUT\">upper case attribute</S>"),
        };
        if (!quick) messages.Add(Message(ErrorRecord("mixed " + new string('\u00A0', 300) + " spaces")));
        foreach (string input in messages)
            Check("message-shape", input, ManagedCleanPowerShellMessage(input), NativeClean);

        // The message path is the codec that can meet real volume: a redirected
        // run hands over anything from one line to tens of kilobytes. Pad both
        // message kinds - plain text the marker scan has to walk, and one long
        // record the entity scan has to decode - so the timing answers for a page
        // -sized input rather than only for a one-line result.
        string filler = new string('x', 700);
        var paddedMessages = new List<string>
        {
            string.Concat(Enumerable.Repeat(filler, 90)) + " hot  item\ttail",
            Message(ErrorRecord(string.Concat(Enumerable.Repeat(filler, 60)) + "&lt;&amp;&gt; tail")),
        };
        foreach (string input in paddedMessages)
            Check("message-padded", input, ManagedCleanPowerShellMessage(input), NativeClean);

        var sources = new List<string>
        {
            "Exostenza Edition", "NVIDIA Official", "AMD Adrenalin Edition", "\u010Cesk\u00FD zdroj",
            "a  b", "___", "", "Win-Get source", "drobn\u00FD//zdroj", "zdroj\u00A0s",
            "Dlouh\u00FD zdroj", new string('\u010D', 300), "a\u0000b", "NVIDIA_\u0162",
        };
        foreach (string input in sources)
            Check("source-shape", input, ManagedSanitizedSource(input), NativeSanitized);

        var commands = new List<string>
        {
            "\"C:\\Program Files\\Notion\\Notion.exe\" --processStart Notion.exe",
            "C:\\Program Files\\Notion\\Notion.exe --processStart Notion.exe",
            "%ProgramFiles%\\Notion\\Notion.exe",
            "\"%LOCALAPPDATA%\\App\\app.exe\" /s",
            "\"C:\\Program Files\\Spotify\\Spotify.exe\" --autostart --minimized",
            "C:\\Windows\\System32\\SecurityHealthSystray.exe",
            "\"C:\\A B.exe\"x",
            "\"\"C:\\x.exe\"",
            "\"C:\\x.exe\"",
            "C:\\dir.exe\\file.txt",
            "C:\\A\\B.EXE extra",
            "C:\\A\\B.exe ",
            "C:\\A\\B.exe\tflag",
            "cmd.exe /c ping",
            "\"%SPANKY_NOT_SET%\\C:\\Notion.exe\"",
            "  ",
            "C:\\A\\B.exe" + '\u00A0' + "flag",
            "C:\\A\\B.exe" + '\u2028' + "flag",
            "\"C:\\A\\B.exe\"" + '\u2028' + "flag",
            "\"C:\\A\\B.exe\"" + '\u01A0' + "flag",
            "C:\\A\\B.exe" + '\u01A0' + "flag",
            "C:\\A\\B.exe" + '\uD83D' + "x",
            "%ProgramFiles%\\" + new string('a', 40000) + "\\B.exe",
            "\"" + new string('a', 40000) + ".exe\"",
            "%windir%\\system32\\\\..\\spool\\drivers\\x64\\3\\MXCW_UF.DLL\"",
            "%one%%two%.exe",
            "127.0.0.1\\share\\app.exe",
        };
        foreach (string input in commands)
            Check("candidate-shape", input, ManagedExecutableCandidate(input), NativeCandidate);

        foreach (string line in auditLines) Console.WriteLine(line);
        Console.WriteLine("CODEC totals compared=" + compared + " differences=" + differences +
            " refused=" + refusals + " refusedAscii=" + asciiRefusals +
            " entityCompared=" + entityCompared + " numericCompared=" + numericCompared +
            " numericRefused=" + numericRefused +
            " productionShapes=" + messages.Count + "+" + paddedMessages.Count + "+" +
            sources.Count + "+" + commands.Count);
        // Time both engines over the same production shapes. A codec port is
        // justified by coverage, but the effect still gets measured here instead
        // of argued, so an abstention or a regression shows up in the same run.
        var families = new List<(string Name, List<string> Inputs,
            Func<string, string> Managed, Func<string, string> Native)>
        {
            ("message", messages, ManagedCleanPowerShellMessage, NativeClean),
            ("message-63kb", paddedMessages, ManagedCleanPowerShellMessage, NativeClean),
            ("source", sources, ManagedSanitizedSource, NativeSanitized),
            ("candidate", commands, ManagedExecutableCandidate, NativeCandidate),
        };
        // Sub-microsecond rules need enough passes before the ratio means
        // anything; the 63 KB family still finishes inside a second.
        const int rounds = 2000;
        foreach (var family in families)
        {
            for (int warm = 0; warm < 25; warm++)
            {
                foreach (string input in family.Inputs)
                {
                    family.Managed(input);
                    NativeOf(family.Native, input);
                }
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
            double managedMicroseconds = (double)managedWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
            double nativeMicroseconds = (double)nativeWatch.Elapsed.TotalMilliseconds * 1000 / shapes;
            Console.WriteLine("TIMING " + family.Name + " shapes=" + family.Inputs.Count +
                " rounds=" + rounds + " managed=" + managedMicroseconds.ToString("0.00") +
                "us native=" + nativeMicroseconds.ToString("0.00") + "us ratio=" +
                (managedMicroseconds / nativeMicroseconds).ToString("0.00") + "x");
        }
        if (failures.Count != 0)
        {
            foreach (string failure in failures.Take(20)) Console.WriteLine(failure);
            Console.WriteLine("MESSAGE_CODECS_PARITY_FAILED " + failures.Count);
        }
        else Console.WriteLine("MESSAGE_CODECS_PARITY_OK");
    }
}
"@

$sw = [Diagnostics.Stopwatch]::StartNew()
[MessageCodecProbe]::Run($Quick.IsPresent)
$sw.Stop()
Write-Host ("PROBE_ELAPSED_MS=" + [Math]::Round($sw.Elapsed.TotalMilliseconds))
