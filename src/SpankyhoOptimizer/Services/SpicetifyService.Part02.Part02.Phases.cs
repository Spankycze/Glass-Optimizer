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

    private static async Task<(bool Handled, ProcessResult Result, ProcessResult Install)> InstallMarketplaceRunPhaseAsync(CancellationToken token)
    {
        string exe = ResolveExecutable();
        if (!File.Exists(exe)) return (true, new ProcessResult(2, string.Empty, "Spicetify není nainstalované."), null!);
        // Fetch with .NET over HTTPS, pin the exact upstream commit and stage
        // a bounded script locally. Never Invoke-Expression a moving URL.
        string stage = Path.Combine(Path.GetTempPath(), "SpankyMarketplace-" + Guid.NewGuid().ToString("N"));
        ProcessResult install;
        try
        {
            var (commit, bytes) = await DownloadPinnedMarketplaceInstallerAsync(token).ConfigureAwait(false);
            Directory.CreateDirectory(stage);
            string source = Path.Combine(stage, "marketplace-install.ps1");
            string wrapper = Path.Combine(stage, "invoke-marketplace.ps1");
            await File.WriteAllBytesAsync(source, bytes, token).ConfigureAwait(false);
            string dir = Path.GetDirectoryName(exe) ?? string.Empty;
            string entry = RustNativeCore.TrySpicetifyBuildMarketplaceWrapper(dir, source, out string nativeEntry)
                ? nativeEntry
                : "$ErrorActionPreference='Stop'; $env:Path='" + EscapePs(dir) +
                  ";'+$env:Path; & '" + EscapePs(source) + "'";
            await File.WriteAllTextAsync(wrapper, entry, new UTF8Encoding(true), token).ConfigureAwait(false);
            LogService.Info("spicetify", "MARKETPLACE_EXEC_PINNED commit=" + commit[..12]);
            install = await UnelevatedProcessRunner.RunAsync(
                "powershell.exe", "-NoLogo -NoProfile -ExecutionPolicy Bypass -File \"" + wrapper + "\"",
                TimeSpan.FromMinutes(4), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { return (true, new ProcessResult(1, string.Empty, ex.Message), null!); }
        finally
        {
            // A canceled or nonzero-exit installer run may still have written
            // the marketplace before dying; drop the status cache unconditionally
            // so the next read reflects what the process actually left behind.
            InvalidateStatusCache();
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
            catch (Exception ex) { LogService.Info("spicetify", "Marketplace staging cleanup: " + ex.Message); }
        }
        return (false, null!, install);
    }
}

