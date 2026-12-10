using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class SpicetifyService
{

    public static async Task<ProcessResult> InstallMarketplaceAsyncPhase2(CancellationToken token, ProcessResult install, SpicetifyStatus afterInstall)
    {
        if (!afterInstall.MarketplaceInstalled)
        {
            string marketplaceRoot = Path.Combine(CustomAppsRoot, "marketplace");
            bool filesReady = Directory.Exists(marketplaceRoot) &&
                              File.Exists(Path.Combine(marketplaceRoot, "manifest.json")) &&
                              File.Exists(Path.Combine(marketplaceRoot, "index.js"));
            if (filesReady)
            {
                ProcessResult repair = await RunCliAsync("config custom_apps marketplace", token, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (repair.Success)
                {
                    if (afterInstall.SpotifyInstalled)
                    {
                        ProcessResult repairApply = await ApplyAsync(token).ConfigureAwait(false);
                        if (!repairApply.Success) return repairApply;
                    }
                    InvalidateStatusCache();
                    afterInstall = await GetStatusAsync(token).ConfigureAwait(false);
                    if (afterInstall.MarketplaceInstalled)
                        LogService.Info("spicetify", "MARKETPLACE_AUTO_REPAIR_OK custom_apps=marketplace");
                }
            }

            if (!afterInstall.MarketplaceInstalled)
            {
                string reason = MarketplaceReadbackReason(afterInstall.SpicetifyInstalled);
                return new ProcessResult(3, install.StdOut,
                    "Marketplace installer skončil bez ověřeného výsledku: " + reason +
                    (string.IsNullOrWhiteSpace(install.StdErr) ? string.Empty : Environment.NewLine + install.StdErr));
            }
        }

        return await InstallMarketplaceAsyncPhase(token, install, afterInstall);
    }
}
