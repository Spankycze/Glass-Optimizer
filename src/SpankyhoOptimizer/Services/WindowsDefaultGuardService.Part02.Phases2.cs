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

    internal static string DescribeAiWindowsRegistryHealthPhase(IReadOnlyList<Finding> findings,
        bool elevated)
    {
        string[] targets = Rules.Select(rule => rule.Name).ToArray();
        var rows = findings.Where(f => targets.Contains(f.Name, StringComparer.Ordinal))
            .ToDictionary(f => f.Name, StringComparer.Ordinal);
        var detail = new List<string>(targets.Length);
        int healthy = 0, drifted = 0, unknown = 0;
        foreach (string name in targets)
        {
            string desired = name switch
            {
                "AutoEndTasks" => "bez agresivního AutoEndTasks=1",
                "HungAppTimeout" => "bez příliš krátkého timeoutu (≤ 2000 ms)",
                "WaitToKillAppTimeout" => "bez příliš krátkého timeoutu (≤ 2000 ms)",
                "WaitToKillServiceTimeout" => "alespoň 5000 ms",
                "TdrDelay" => "Windows Default (bez ručního přepisu)",
                "GameDVR_FSEBehaviorMode" => "bez vynucené hodnoty 2",
                "GPU Priority" => "8 (MMCSS Games)",
                "DisablePagingExecutive" => "0 nebo výchozí Windows",
                "LargeSystemCache" => "0 nebo výchozí Windows",
                "SvcHostSplitThresholdInKB" => "bez extrémní hodnoty 0xFFFFFFFF",
                "SystemResponsiveness" => "20 (MMCSS)",
                _ => "bez nevhodného přepisu"
            };
            if (!rows.TryGetValue(name, out var item) ||
                item.Current is "(nezjištěno)" or "(nepodporováno)" ||
                item.Current.StartsWith("(nepodporovaný typ:", StringComparison.Ordinal))
            {
                unknown++;
                detail.Add(name + ": neověřeno");
                continue;
            }
            if (!item.NeedsRepair)
            {
                healthy++;
                detail.Add(name + ": OK (" + desired + ")");
                continue;
            }
            drifted++;
            // HKCU rules are repairable without elevation. Only HKLM
            // approval requires an already elevated process or explicit UAC.
            bool canRepair = elevated || Rules.Any(rule =>
                rule.Name == name && rule.Hive == RegistryHive.CurrentUser);
            bool paused = false;
            if (item.Approved && canRepair)
            {
                string tokenKey = item.GroupId + "/" + item.Name;
                lock (Sync)
                    paused = ShouldDeferRepeat(false,
                        RecentRepairs.TryGetValue(tokenKey, out var recent) ? recent : null,
                        DateTime.UtcNow);
            }
            string action = DescribeAutoRestoreAction(item.Approved, canRepair, paused);
            detail.Add(name + ": odchylka " + item.Current + " → " + desired + " (" + action + ")");
        }
        // Registry Rules cover narrow HKCU and HKLM overrides. HKLM repairs
        // require an already elevated process or explicit UAC; Green Ethernet
        // is monitor-only and may NEVER reconfigure the active NIC on a timer.
        return DescribeAiWindowsRegistryHealthPhase(findings, targets, detail, healthy, drifted, unknown);
    }
}

