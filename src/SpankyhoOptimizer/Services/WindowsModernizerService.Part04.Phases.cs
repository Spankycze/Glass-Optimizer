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

    private static async Task<List<string>> ApplyAdaptiveFindingsPhaseAsync(AdaptiveScanReport report, CancellationToken token)
    {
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
}

