using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// AI manages *idle applications* rather than indiscriminately disabling
// Windows services. One observation pass per minute, one change per pass.
// Never kills a process, edits driver/service Start types or disables an updater.
// Ownership is durable; actual program use, AI-off or failed recovery brings
// the original state back. No restart/install needed.
internal sealed record AiThirdPartyFeedbackView(
    string Kind, string Id, string AppKey, DateTime UpdatedUtc,
    string Verdict, string Detail);

internal static partial class AiThirdPartyIdlePolicy
{
    internal static readonly string[] AppKeys =
    {
        "discord", "teams", "spotify", "slack", "zoom"
    };

    internal static readonly (string App, string Name)[] Services = Array.Empty<(string App, string Name)>();

    internal static readonly (string App, string Prefix)[] Tasks = Array.Empty<(string App, string Prefix)>();

    private static readonly string[] UnsafeStartupLabels =
    {
        "updater", "update service", "anti-cheat", "anticheat",
        "security", "defender", "gearlink", "armoury", "firmware"
    };


    // Legacy oracle is intentionally confined to this in-memory smoke.
    // It compares the old string-lowering/path-filename implementation
    // against the new zero-copy span + shared canonical-name index for
    // every approved executable and denied updater/security variant.
    internal static bool RunStartupExecutableAllocationParitySmoke()
    {
        static bool Old(string app, StartupEntry entry)
        {
            if (!entry.Enabled || !entry.CanToggle ||
                !entry.SourceKind.Equals("Registry", StringComparison.OrdinalIgnoreCase) ||
                entry.Hive != Microsoft.Win32.RegistryHive.CurrentUser ||
                !entry.RunPath.Equals(
                    @"Software\Microsoft\Windows\CurrentVersion\Run",
                    StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(entry.FilePath))
                return false;
            string executable = Path.GetFileName(entry.FilePath);
            if (string.IsNullOrWhiteSpace(executable) ||
                !Path.IsPathFullyQualified(entry.FilePath))
                return false;
            bool recognized = app.ToLowerInvariant() switch
            {
                "discord" => executable.Equals("discord.exe", StringComparison.OrdinalIgnoreCase),
                "teams" => executable.Equals("ms-teams.exe", StringComparison.OrdinalIgnoreCase) ||
                           executable.Equals("Teams.exe", StringComparison.OrdinalIgnoreCase),
                "spotify" => executable.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase),
                "slack" => executable.Equals("slack.exe", StringComparison.OrdinalIgnoreCase),
                "zoom" => executable.Equals("Zoom.exe", StringComparison.OrdinalIgnoreCase) ||
                          executable.Equals("ZoomWorkplace.exe", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
            if (!recognized) return false;
            foreach (string unsafeName in UnsafeStartupLabels)
                if (entry.Name.Contains(unsafeName, StringComparison.OrdinalIgnoreCase))
                    return false;
            return true;
        }
        var files = new[]
        {
            "discord.exe", "ms-teams.exe", "Teams.exe", "Spotify.exe", "slack.exe",
            "Zoom.exe", "ZoomWorkplace.exe", "Update.exe", "Defender.exe"
        };
        var appNames = new List<string>(AppKeys.Length * 2 + 5);
        foreach (string app in AppKeys)
        {
            appNames.Add(app);
            appNames.Add(app.ToUpperInvariant());
            if (!string.Equals(BackgroundActivityService.GetAiCanonicalManagedKey(app),
                    app, StringComparison.Ordinal) ||
                !string.Equals(BackgroundActivityService.GetAiCanonicalManagedKey(
                    app.ToUpperInvariant()), app, StringComparison.Ordinal))
                return false;
        }
        appNames.AddRange(new[] { "windows", "unknown" });
        if (BackgroundActivityService.GetAiCanonicalManagedKey("windows") != null)
            return false;
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        foreach (string app in appNames)
        foreach (string file in files)
        {
            var entry = new StartupEntry("fixture", "Fixture",
                @"C:\Apps\" + file,
                Microsoft.Win32.RegistryHive.CurrentUser, run, true,
                "Fixture", @"C:\Apps\" + file);
            foreach (StartupEntry row in new[]
            {
                entry, entry with { Name = "Fixture GearLink" },
                entry with { Name = "Fixture updater" },
                entry with { Name = "Fixture security" },
                entry with { FilePath = "relative\\" + file },
                entry with { RunPath = run + "Once" },
                entry with { Hive = Microsoft.Win32.RegistryHive.LocalMachine },
                entry with { SourceKind = "TaskScheduler" },
                entry with { Enabled = false }, entry with { CanToggle = false },
                entry with { FilePath = @"C:\Apps\UPDATER\Update.exe" },
                entry with { FilePath = @"C:\Apps\" + file.ToUpperInvariant() }
            })
                if (CanManageStartup(app, row) != Old(app, row))
                    return false;
        }
        return true;
    }


}
