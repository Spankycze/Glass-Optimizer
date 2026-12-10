using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{
    public static WindowsModernizerSnapshot ReadSnapshot()
    {
        var services = ReadModernizerServices();
        ActiveNetworkAdapter? activeAdapter = ReadActiveNetworkAdapter();
        return new WindowsModernizerSnapshot(
            UiBaselineMatches(),
            SearchCleanupMatches(),
            FileDialogProfileMatches(),
            ReadDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec") == 0,
            false,
            ReadDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled") != 1,
            services.LltdioManual,
            services.VendorPresent,
            services.VendorTuned,
            services.ArmouryPresent,
            services.ArmouryDisabled,
            activeAdapter?.Mtu,
            HasRssOverrides(activeAdapter));
    }

    public static void InvalidateAdaptiveScanCache()
    {
        lock (Gate)
        {
            _adaptiveCache = null;
            _adaptiveCacheUtc = default;
        }
    }

    public static async Task<IReadOnlyList<string>> ApplyAdaptiveRecommendedAsync(AdaptiveScanReport report, CancellationToken token)
    {
        // Several findings write directly in this loop and the brokered worker
        // may finish before its answer is lost; whenever the method leaves, the
        // adaptive scan cache must stop serving the pre-apply report.
        try
        {
            if (ShouldBrokerPrivilegedMutation)
                return await WorkerClientService.RunAsync<string[]>(
                    "modernizer-adaptive",
                    WorkerPayloads.Encode(new ModernizerAdaptiveRequest(report)),
                    TimeSpan.FromMinutes(10),
                    token).ConfigureAwait(false);

            var applied = new List<string>();
            bool uiBaselineApplied = false;
            foreach (AdaptiveTweakFinding finding in report.Findings.Where(x => x.SafeAutoApply && x.State == AdaptiveTweakState.Needed))
            {
                token.ThrowIfCancellationRequested();
            switch (finding.Id)
            {
                case "ui.baseline":
                case "ui.search":
                    if (!uiBaselineApplied)
                    {
                        await ApplyUiBaselineAsync(token).ConfigureAwait(false);
                        uiBaselineApplied = true;
                        applied.Add("Windows UI / Search baseline");
                    }
                    break;
                case "ui.filedialogs":
                    ApplyFileDialogProfile();
                    applied.Add(finding.Title);
                    break;
                case "startup.delay":
                    BackupReg("startup.delay", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                    SetDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
                    applied.Add(finding.Title);
                    break;
                case "system.maintenance":
                    await ApplySystemMaintenanceAsync(token).ConfigureAwait(false);
                    applied.Add(finding.Title);
                    break;
                case "vendor.armoury-download":
                    await ApplyArmouryDownloadOnlyAsync(token).ConfigureAwait(false);
                    applied.Add(finding.Title);
                    break;
                case "network.rss-mtu":
                    await OptimizeNetworkAsync(token).ConfigureAwait(false);
                    applied.Add(finding.Title);
                    break;
                case "task.startallback-update":
                    await SetTaskEnabledByNameAsync("StartAllBack Update", false, token).ConfigureAwait(false);
                    applied.Add(finding.Title);
                    break;
                case "task.asus-p508":
                    await SetTaskEnabledByNameAsync("P508PowerAgent_sdk", false, token).ConfigureAwait(false);
                    applied.Add(finding.Title);
                    break;
                default:
                    if (finding.Id.StartsWith("startup.run:", StringComparison.Ordinal))
                    {
                        string name = finding.Id["startup.run:".Length..];
                        var entry = EnumerateStartupRunEntries().FirstOrDefault(x => x.UserScope && x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (entry.Name != null)
                        {
                            (_, int delay) = ClassifySafeDelayedStartup(entry.Name, entry.Command);
                            await StageRunEntryAsync(entry.Name, "Spankyho Optimizer - delayed - " + SanitizeTaskName(entry.Name), delay, token).ConfigureAwait(false);
                            applied.Add(finding.Title);
                        }
                    }
                    else if (finding.Id.StartsWith("vendor.service:", StringComparison.Ordinal))
                    {
                        string service = finding.Id["vendor.service:".Length..];
                        await ApplyVendorServiceOnlyAsync(service, token).ConfigureAwait(false);
                        applied.Add(finding.Title);
                    }
                    else if (finding.Id.StartsWith("context:", StringComparison.Ordinal))
                    {
                        ApplyContextMenuFinding(finding.Id["context:".Length..]);
                        applied.Add(finding.Title);
                    }
                    break;
            }
        }
            InvalidateAdaptiveScanCache();
            return applied;
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
    }

    private static async Task<Dictionary<string, ProcessUsage>?> CaptureProcessUsageAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var nativeFirst = RustNativeCore.TryGetProcessUsageSnapshot();
        if (nativeFirst is null) return null;
        var first = nativeFirst.ToDictionary(
            process => process.Id,
            process => (process.Name, process.CpuTicks),
            EqualityComparer<int>.Default);
        await Task.Delay(250, token).ConfigureAwait(false);
        var agg = new Dictionary<string, (int Count, long Private, double Cpu)>(StringComparer.OrdinalIgnoreCase);
        var nativeSecond = RustNativeCore.TryGetProcessUsageSnapshot();
        if (nativeSecond is null) return null;
        foreach (var process in nativeSecond)
        {
            token.ThrowIfCancellationRequested();
            if (!first.TryGetValue(process.Id, out var initial) ||
                !string.Equals(initial.Name, process.Name, StringComparison.OrdinalIgnoreCase))
                continue;
            double cpu = process.CpuTicks >= initial.CpuTicks
                ? (process.CpuTicks - initial.CpuTicks) / 10_000_000d
                : 0;
            if (!agg.TryGetValue(process.Name, out var current)) current = default;
            agg[process.Name] = (current.Count + 1,
                SaturatedAdd(current.Private, process.PrivateBytes), current.Cpu + cpu);
        }
        return agg.ToDictionary(x => x.Key,
            x => new ProcessUsage(x.Value.Count, x.Value.Private, x.Value.Cpu),
            StringComparer.OrdinalIgnoreCase);
    }

    private static long SaturatedAdd(long existing, long next) =>
        next > 0 && existing > long.MaxValue - next ? long.MaxValue : existing + next;

    private static string? ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        string expanded = Environment.ExpandEnvironmentVariables(command.Trim());
        if (expanded.StartsWith('"'))
        {
            int end = expanded.IndexOf('"', 1);
            if (end > 1) return expanded[1..end];
        }
        int exe = expanded.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe >= 0) return expanded[..(exe + 4)].Trim().Trim('"');
        int space = expanded.IndexOf(' ');
        return (space > 0 ? expanded[..space] : expanded).Trim().Trim('"');
    }

    private static string ProcessUsageForCommand(string command, Dictionary<string, ProcessUsage>? proc)
    {
        if (proc is null) return "procesní údaje nedostupné";
        string? exe = ExtractExecutablePath(command);
        string name = exe == null ? string.Empty : Path.GetFileNameWithoutExtension(exe);
        if (!string.IsNullOrWhiteSpace(name) && proc.TryGetValue(name, out var usage))
            return usage.Summary;
        return "proces neběží";
    }

    private static (string Name, string Command, bool UserScope)[] EnumerateStartupRunEntries()
    {
        var list = new List<(string Name,string Command,bool UserScope)>();
        foreach (var tuple in new[] {
            (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", true),
            (RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", false)
        })
        {
            try
            {
                // One native enumeration hands back name, type and data for the
                // whole key, where the managed reader lists the names and then
                // looks each one up again. The unnamed default value has no
                // managed name to enumerate, so it stays out of the list.
                IReadOnlyList<RustNativeCore.RegistryValueRow>? rows =
                    RustNativeCore.TryReadRegistryKeyValues(tuple.Item1, RegistryView.Registry64, tuple.Item2);
                if (rows is not null)
                {
                    foreach (var row in rows)
                    {
                        if (row.Name.Length == 0) continue;
                        string nativeCmd = row.Value?.ToString() ?? "";
                        if (!string.IsNullOrWhiteSpace(nativeCmd)) list.Add((row.Name, nativeCmd, tuple.Item3));
                    }
                    continue;
                }

                using var b = RegistryKey.OpenBaseKey(tuple.Item1, RegistryView.Registry64);
                using var k = b.OpenSubKey(tuple.Item2);
                if (k == null) continue;
                foreach (string name in k.GetValueNames())
                {
                    string cmd = k.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                    if (!string.IsNullOrWhiteSpace(cmd)) list.Add((name, cmd, tuple.Item3));
                }
            }
            catch { }
        }
        return list.ToArray();
    }

    private static string[] EnumerateStartupFolderItems()
    {
        var items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
        })
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string path in Directory.EnumerateFileSystemEntries(dir))
                    items.Add(Path.GetFileName(path));
            }
            catch { }
        }
        return items.ToArray();
    }

    private static (bool Safe, int DelaySeconds) ClassifySafeDelayedStartup(string name, string command)
    {
        string text = (name + " " + command).ToLowerInvariant();
        if (text.Contains("spotify")) return (true, 35);
        if (text.Contains("adobe") && (text.Contains("update") || text.Contains("creative cloud"))) return (true, 45);
        if (text.Contains("teams") || text.Contains("ms-teams")) return (true, 30);
        return (false, 0);
    }
}
