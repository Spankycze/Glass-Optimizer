param([switch]$RefreshDocument)
$ErrorActionPreference = 'Stop'

# Dávka 97: tabulka resolverů ze staženého dokumentu se skládá v jádře.
#
# Jednotkou parity je celá tabulka, jak ji vidí volající: pole protocol,
# address, port, tls_host, provider ve stejném pořadí a se stejným slučováním
# klíčů. Tři implementace běží nad týmiž vstupy:
#   Oracle   = managed builder, který ve službě stál před portem. Je opsaný
#              zde, aby oracle zůstal čitelný i po portu;
#   Wired    = produkční `DnsResolverCatalogService.ParseUpstreamSource`, tedy
#              cesta už native-first, včetně mapování na `DnsResolverDefinition`
#              a včetně managed fallbacku, který v ní zůstal;
#   Answered = `RustNativeCore.TryParseDnsUpstream`, které říká, zda daný
#              vstup odpovědělo jádro, nebo fallback.
# Bez třetího měření by sonda prošla i tam, kde jádro chybí – obě cesty pak
# vrací tutéž tabulku a nula rozdílů by znamenala jen to, že se přes hranici
# FFI nejelo. `NATIVE_ANSWERS` proto musí být větší než nula.
#
# Dokument se stahuje týž public text, jaký stahuje služba; bez sítě sonda
# selže hlasitě a nic nenahrazuje. Řídicí znak uvnitř uvozovek je záměrný
# ne-verdikt: řádková tabulka ho nepnese, takže služba čte text sama.
#
# Časy zde slouží jen jako kontrola, že se poměry opakují: první běh po
# seskládání typu má JIT ohřev (naměřeno 1,443/1,561 ms), druhý už sedí na
# měření z konsolového projektu, které je publikovaný základ (0,535/0,886/0,343
# proti 0,520/0,752/0,344 ms).
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$repoRoot = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = @(
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Release\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll",
    "$repoRoot\src\SpankyhoOptimizer.Core\bin\Debug\net11.0-windows10.0.26100.0\SpankyhoOptimizer.Core.dll"
) | Where-Object { Test-Path $_ } |
    Sort-Object { (Get-Item $_).LastWriteTimeUtc } -Descending |
    Select-Object -First 1
if (-not $coreDll) { throw 'Neexistuje SpankyhoOptimizer.Core.dll – sonda musí mířit na čerstvý Debug nebo Release.' }

$uri = 'https://raw.githubusercontent.com/center2055/DNS-Hop/main/src/DNSHop.App/Services/DnsServerListService.cs'
$corpusPath = Join-Path $env:TEMP 'dns-upstream.cs'
if ($RefreshDocument -or -not (Test-Path $corpusPath)) {
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $corpusPath
}

# LoadLibrary podle základního jména vrátí už načtený modul, takže jádro najde
# i DllImport ve službě, který zná jen název DLL.
$env:PATH = (Split-Path $dllPath) + ';' + $env:PATH
[void][System.Runtime.InteropServices.NativeLibrary]::Load($dllPath)

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public static class DnsUpstreamProbe
{
    [DllImport(@"$dllPath", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(@"$dllPath", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr spanky_parse_dns_upstream_utf8(
        IntPtr buffer, IntPtr capacity, IntPtr source, IntPtr sourceLength);

    private static Type _catalog;
    private static Type _facade;
    private static MethodInfo _parse;
    private static MethodInfo _tryParse;
    private static int _differences;
    private static int _nativeAnswers;
    private static int _fallbacks;
    private static readonly List<string> _report = new List<string>();

    public static string Run(string corpusPath, string corePath)
    {
        Line("ABI 0x" + spanky_native_version().ToString("X8"));
        var core = Assembly.LoadFrom(corePath);
        _catalog = core.GetType("SpankyhoOptimizer.Services.DnsResolverCatalogService", true);
        _facade = core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        _parse = _catalog.GetMethod("ParseUpstreamSource",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        _tryParse = _facade.GetMethod("TryParseDnsUpstream",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Line("CANDIDATE " + _catalog.Name + "." + _parse.Name + " (produkcni cesta)");

        string corpus = File.ReadAllText(corpusPath);
        Line("CORPUS_BYTES " + corpus.Length + " LITERAL_OCCURRENCES " +
            Regex.Matches(corpus, "Create(UdpTcp|Doh|Dot|Doq)\\(").Count);

        Compare("live document", corpus);
        foreach (var text in Synthetics())
            Compare("synthetic", text);

        Measure(corpus);
        Line("NATIVE_ANSWERS " + _nativeAnswers + " FALLBACKS " + _fallbacks);
        Line(_differences == 0 && _nativeAnswers > 0 ? "PARITY_OK" :
            "PARITY_FAIL differences=" + _differences + " nativeAnswers=" + _nativeAnswers);
        return string.Join(Environment.NewLine, _report);
    }

    // Managed builder tak, jak stál ve službě pred portem.
    private static List<string[]> Oracle(string source)
    {
        var list = new List<string[]>();

        foreach (Match m in Regex.Matches(source,
            @"CreateUdpTcp\(""([^""]+)""\s*,\s*""([^""]+)""(?:\s*,\s*(\d+))?\)"))
        {
            var g = Groups(m);
            int port = Has(m, 3) && int.TryParse(g[3], out int p) ? p : 53;
            list.Add(Row("UdpTcp", g[1], port, "", g[2]));
        }

        foreach (Match m in Regex.Matches(source,
            @"CreateDoh\(""([^""]+)""\s*,\s*""([^""]+)""\)"))
        {
            var g = Groups(m);
            if (!Uri.TryCreate(g[1], UriKind.Absolute, out Uri uri)) continue;
            list.Add(Row("Doh", g[1], uri.Port, "", g[2]));
        }

        foreach (Match m in Regex.Matches(source,
            @"CreateDot\(""([^""]+)""\s*,\s*""([^""]+)""\s*,\s*""([^""]+)""(?:\s*,\s*(\d+))?\)"))
        {
            var g = Groups(m);
            int port = Has(m, 4) && int.TryParse(g[4], out int p) ? p : 853;
            list.Add(Row("Dot", g[1], port, g[2], g[3]));
        }

        foreach (Match m in Regex.Matches(source,
            @"CreateDoq\(""([^""]+)""\s*,\s*""([^""]+)""(?:\s*,\s*""([^""]*)"")?(?:\s*,\s*(\d+))?\)"))
        {
            var g = Groups(m);
            int port = Has(m, 4) && int.TryParse(g[4], out int p) ? p : 853;
            string tls = Has(m, 3) && g[3].Trim().Length != 0 ? g[3] : g[1];
            list.Add(Row("Doq", g[1], port, tls, g[2]));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string[]>();
        foreach (var row in list.Where(IsValid))
        {
            if (!seen.Add(row[0] + "|" + row[1] + "|" + row[2] + "|" + row[3])) continue;
            result.Add(row);
        }
        return result;
    }

    private static string[] Row(string protocol, string address, int port, string tls, string provider)
        => new[] { protocol, address, port.ToString(CultureInfo.InvariantCulture), tls, provider };

    private static bool Has(Match m, int group) => m.Groups[group].Success;

    private static Dictionary<int, string> Groups(Match m)
    {
        var map = new Dictionary<int, string>();
        for (int i = 1; i < m.Groups.Count; i++)
            map[i] = m.Groups[i].Success ? m.Groups[i].Value : null;
        return map;
    }

    private static bool IsValid(string[] row)
    {
        if (row[4] == null || row[4].Trim().Length == 0) return false;
        if (row[1].Trim().Length == 0) return false;
        int port = int.Parse(row[2], CultureInfo.InvariantCulture);
        if (port < 1 || port > 65535) return false;
        if (row[0] == "Doh")
            return Uri.TryCreate(row[1], UriKind.Absolute, out Uri u) && u.Scheme == Uri.UriSchemeHttps;
        return true;
    }

    // Produkni odpoved, prectena bez jmena internal typu.
    private static List<string[]> Wired(string source)
    {
        var rows = new List<string[]>();
        var list = (IEnumerable)_parse.Invoke(null, new object[] { source });
        foreach (object item in list)
        {
            var type = item.GetType();
            rows.Add(new[]
            {
                type.GetProperty("Protocol").GetValue(item).ToString(),
                (string)type.GetProperty("Address").GetValue(item),
                ((int)type.GetProperty("Port").GetValue(item)).ToString(CultureInfo.InvariantCulture),
                (string)type.GetProperty("TlsHost").GetValue(item),
                (string)type.GetProperty("Provider").GetValue(item)
            });
        }
        return rows;
    }

    private static bool NativeAnswered(string source)
        => _tryParse.Invoke(null, new object[] { source }) != null;

    private static void Compare(string label, string source)
    {
        var expected = Oracle(source);
        var actual = Wired(source);
        if (NativeAnswered(source)) _nativeAnswers++; else _fallbacks++;

        if (expected.Count != actual.Count)
        {
            _differences++;
            Line("DIFF " + label + " count " + expected.Count + " vs " + actual.Count +
                " in " + Show(source));
        }
        for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
        {
            if (!expected[i].SequenceEqual(actual[i]))
            {
                _differences++;
                Line("DIFF " + label + " row " + i + " " + Show(source) +
                    " oracle=" + string.Join("~", expected[i]) + " wired=" + string.Join("~", actual[i]));
            }
        }
    }

    private static string Show(string source)
    {
        var one = source.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        return one.Length > 160 ? one.Substring(0, 160) : one;
    }

    private static IEnumerable<string> Synthetics()
    {
        var endpoints = new[]
        {
            "https://dns.google/dns-query", "HTTPS://DNS.GOOGLE", "https://dns.google:8443",
            "https://dns.google:0", "https://dns.google:65536", "https://dns.google:99999",
            "https://dns.google:", "https://dns.google", "http://dns.google", "https:/dns.google",
            "https://", "dns.google", "https://user@dns.google", "https://[2001:4860:4860::8888]",
            "https://[2001:4860:4860::8888]:8443", "https://dns.google./", "https://1.1.1.1",
            "https://dns google", "https://dns.google ", " https://dns.google",
            "https://dns.google?x=1", "https://dns.google#frag", "https://%.bad",
            "https://dn\u00e9s.google", "not a uri",
            "https://dns.google:0443", "https://:443", "https://dns.google:1_0",
            "https://dns.google:443/", "https://dns.google:00443", "https://[::1]",
            "https://[::1]:853", "https://dns.google[a]", "https://dns.google%", "ftp://dns.google",
            "https://user:pass@dns.google:8443/x", "https://xn--80ak6aa92e.com",
        };
        foreach (var endpoint in endpoints)
            yield return "CreateDoh(\"" + endpoint + "\", \"Probe\")";

        // Ripcove znaky mimo uvozovky (mezery, tab, nove radky) a porty,
        // které managed int.TryParse nepřijme.
        var spacings = new[]
        {
            "\"A\",\"B\"", "\"A\" , \"B\"", "\"A\",\t\"B\"", "\"A\"\n,\"B\"",
            "\"A\",\"B\" )", "\"A\",\"B\",", "\"A\",\"B\",x)", "\"A\",\"B\",70x)",
            "\"A\",\"B\",70)", "\"A\",\"B\",-1)", "\"A\",\"B\",+1)",
            "\"A\",\"B\",2147483648)", "\"A\",\"B\",0x53)", "\"\",\"B\"", "\"A\",\"\"",
            "\"A\"", "\"A\" , \"B\" ,  53 )",
        };
        foreach (var spacing in spacings)
        {
            yield return "CreateUdpTcp(" + spacing.Replace("A", "1.1.1.1").Replace("B", "Probe") + ")";
            yield return "CreateDoh(" + spacing.Replace("A", "https://dns.google").Replace("B", "Probe") + ")";
            yield return "CreateDot(" + spacing.Replace("A", "dns.google").Replace("B", "Probe") + ")";
            yield return "CreateDoq(" + spacing.Replace("A", "dns.google").Replace("B", "Probe") + ")";
            yield return "CreateDoq(\"dns.google\", \"Probe\", \"tls.example\", 853)";
            yield return "CreateDoq(\"dns.google\", \"Probe\", \"tls.example\")";
            yield return "CreateDoq(\"dns.google\", \"Probe\", 853)";
            yield return "CreateDoq(\"dns.google\", \"Probe\", \" \", 853)";
            yield return "CreateDot(\"dns.google\", \"\", \"Probe\", 853)";
            yield return "CreateDot(\"dns.google\", \"tls.example\", \"Probe\")";
        }

        yield return "CreateUdpTcp(\"1.1.1.1\", \"Dup\")\nCreateUdpTcp(\"1.1.1.1\", \"dup\")";
        yield return "CreateUdpTcp(\"1.1.1.1\", \"First\")\nCreateUdpTcp(\"9.9.9.9\", \"Second\")";
        yield return "CreateDoh(\"https://a.example\", \"Same\")\nCreateDoh(\"https://A.EXAMPLE\", \"Same again\")";
        // Řídicí znak uvnitř argumentu: `[^"]+` ho chytí, řádková tabulka ho
        // nepnese, proto je to ne-verdikt a fallback – ne rozdíl.
        yield return "CreateUdpTcp(\"8.8.8.8\", \"Goog\tle\")";
        yield return "CreateUdpTcp(\"8.8.8.8\", \"Goog\r\nle\")";
        yield return "CreateDoh(\"https://dns.google\", \"Google\tTab\")";
        yield return "CreateDoh(\"https://\tdns.google\", \"Probe\")";
        yield return string.Empty;
        yield return "no call sites at all";
    }

    private static void Measure(string corpus)
    {
        for (int i = 0; i < 30; i++) { Oracle(corpus); Wired(corpus); }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 200; i++) Oracle(corpus);
        sw.Stop();
        double oracleMs = sw.Elapsed.TotalMilliseconds / 200.0;
        sw.Restart();
        for (int i = 0; i < 200; i++) Wired(corpus);
        sw.Stop();
        double wiredMs = sw.Elapsed.TotalMilliseconds / 200.0;
        Line("TIMING_ORACLE_MS " + oracleMs.ToString("0.000", CultureInfo.InvariantCulture));
        Line("TIMING_WIRED_MS " + wiredMs.ToString("0.000", CultureInfo.InvariantCulture));

        // Sken bez prekodovani, aby pomalejsi celek nepusobil jako pomalejsi
        // parser – ridici cast se meri zvlast.
        var rawBytes = Encoding.UTF8.GetBytes(corpus);
        var handle = GCHandle.Alloc(rawBytes, GCHandleType.Pinned);
        try
        {
            int size = (int)spanky_parse_dns_upstream_utf8(IntPtr.Zero, IntPtr.Zero,
                handle.AddrOfPinnedObject(), (IntPtr)rawBytes.Length);
            var scratch = Marshal.AllocHGlobal(size);
            try
            {
                sw.Restart();
                for (int i = 0; i < 200; i++)
                    spanky_parse_dns_upstream_utf8(scratch, (IntPtr)size,
                        handle.AddrOfPinnedObject(), (IntPtr)rawBytes.Length);
                sw.Stop();
            }
            finally { Marshal.FreeHGlobal(scratch); }
        }
        finally { handle.Free(); }
        Line("TIMING_RAW_NATIVE_MS " +
            (sw.Elapsed.TotalMilliseconds / 200.0).ToString("0.000", CultureInfo.InvariantCulture));
    }

    private static void Line(string text)
    {
        _report.Add(text);
    }
}
"@

$report = [DnsUpstreamProbe]::Run($corpusPath, $coreDll)
Write-Output $report
Write-Output ("CORE " + $coreDll)
if ($report -match 'PARITY_OK') { exit 0 } else { exit 1 }
