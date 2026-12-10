using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    internal static string DescribeAiWindowsRegistryHealthPhase(IReadOnlyList<Finding> findings, string[] targets, System.Collections.Generic.List<string> detail, int healthy, int drifted, int unknown)
    {
        string ethernet = "Green Ethernet: stav neověřen; požadováno vypnuto (ruční UAC u PC)";
        Finding? green = findings.FirstOrDefault(f => f.GroupId == "green-ethernet");
        if (green != null)
        {
            ethernet = green.Current switch
            {
                "Disabled" => "Green Ethernet: vypnuto (tvoje výjimka, OK)",
                "Enabled" => "Green Ethernet: zapnuto → vypnout ručně přes UAC přímo u PC",
                _ => "Green Ethernet: neověřeno (bez automatického síťového zásahu)"
            };
        }
        return "AI dohled nad registry (pravidlový, bez cloudového modelu): " +
            healthy + "/" + targets.Length + " v pořádku, " + drifted + " odchylek, " +
            unknown + " neověřeno.\n" +
            "Stav na AI stránce je jednorázový snímek při otevření. " +
            "Samostatný Windows Default Guard provádí kontrolu každých 5 minut " +
            "při běžícím aktuálním Optimizeru; opravy HKLM vyžadují správce nebo ruční UAC.\n" +
            string.Join("\n", detail) + "\n" + ethernet;
    }
}
