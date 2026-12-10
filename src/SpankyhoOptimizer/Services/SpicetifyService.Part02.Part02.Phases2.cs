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

    public static async Task<ProcessResult> InstallMarketplaceAsyncPhase(CancellationToken token, ProcessResult install, SpicetifyStatus afterInstall)
    {
        if (afterInstall.SpotifyInstalled)
        {
            ProcessResult apply = await ApplyAsync(token).ConfigureAwait(false);
            if (!apply.Success)
            {
                string stdout = string.Join(Environment.NewLine,
                    new[] { install.StdOut, apply.StdOut }.Where(x => !string.IsNullOrWhiteSpace(x)));
                string stderr = "Marketplace je nakonfigurovaný, ale finální Spicetify apply selhalo." +
                    (string.IsNullOrWhiteSpace(apply.StdErr) ? string.Empty : Environment.NewLine + apply.StdErr);
                return new ProcessResult(apply.ExitCode, stdout, stderr);
            }
        }

        InvalidateStatusCache();
        SpicetifyStatus verified = await GetStatusAsync(token).ConfigureAwait(false);
        if (!verified.MarketplaceInstalled)
            return new ProcessResult(4, install.StdOut,
                "Marketplace read-back po apply selhal: " + MarketplaceReadbackReason(verified.SpicetifyInstalled));

        string outText = string.Join(Environment.NewLine, new[]
        {
            install.StdOut.Trim(),
            verified.SpotifyInstalled
                ? "Marketplace ověřen v configu a Spicetify apply dokončen."
                : "Marketplace ověřen v configu; Spotify není nainstalované, apply se přeskočilo."
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new ProcessResult(0, outText, install.StdErr);
    }
}
