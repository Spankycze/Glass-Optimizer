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
    private static async Task<ProcessResult> DownloadAndInstallSpotifyAsync(CancellationToken token, Action<string>? onOutput)
    {
        string installer = Path.Combine(Path.GetTempPath(), $"SpotifyFullSetupX64-{Guid.NewGuid():N}.exe");
        try
        {
            onOutput?.Invoke("Stahuji oficiální Spotify installer…");
            using var response = await SpotifyHttp.GetAsync(SpotifyInstallerUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;
            {
                await using Stream input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var output = new FileStream(installer, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
                byte[] buffer = new byte[131072]; long received = 0; int lastPct = -1;
                while (true)
                {
                    int read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false); received += read;
                    if (total > 0)
                    {
                        int pct = (int)Math.Clamp(received * 100L / total, 0, 100);
                        if (pct != lastPct) { lastPct = pct; onOutput?.Invoke($"{pct}% • Stahuji Spotify ({received / 1048576d:0.0}/{total / 1048576d:0.0} MB)"); }
                    }
                }
                await output.FlushAsync(token).ConfigureAwait(false);
            }
            onOutput?.Invoke("100% • Staženo, ověřuji digitální podpis Spotify…");
            token.ThrowIfCancellationRequested();
            if (!AuthenticodeVerifier.TryVerify(installer, "Spotify", out string signatureDetail))
                return new ProcessResult(5, string.Empty,
                    "Stažený Spotify installer neprošel ověřením digitálního podpisu. " + signatureDetail);
            LogService.Info("spicetify", "Spotify installer Authenticode OK signer=" + signatureDetail);

            onOutput?.Invoke("Instaluji Spotify jako běžný uživatel…");
            return await UnelevatedProcessRunner.RunAsync(installer, "/silent /skip-app-launch",
                TimeSpan.FromMinutes(6), token, onOutput).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ProcessResult(1, string.Empty, ex.Message);
        }
        finally { try { File.Delete(installer); } catch { } }
    }

    public static Task<ProcessResult> InstallAsync(CancellationToken token) =>
        RunWingetAsync("install --id Spicetify.Spicetify -e --accept-source-agreements --accept-package-agreements --silent --disable-interactivity", token);

    public static Task<ProcessResult> UpdateAsync(CancellationToken token) =>
        RunWingetAsync("upgrade --id Spicetify.Spicetify -e --accept-source-agreements --accept-package-agreements --silent --disable-interactivity", token);

    public static Task<ProcessResult> UninstallAsync(CancellationToken token) =>
        RunWingetAsync("uninstall --id Spicetify.Spicetify -e --silent --disable-interactivity", token);

    public static Task<ProcessResult> BackupApplyAsync(CancellationToken token) => RunCliAsync("backup apply", token, TimeSpan.FromMinutes(4));

    public static Task<ProcessResult> ApplyAsync(CancellationToken token) => RunCliAsync("apply", token, TimeSpan.FromMinutes(3));

    public static Task<ProcessResult> RestoreAsync(CancellationToken token) => RunCliAsync("restore", token, TimeSpan.FromMinutes(3));

    public static Task<ProcessResult> RestartAsync(CancellationToken token) => RunCliAsync("restart", token, TimeSpan.FromSeconds(45));

    public static async Task<ProcessResult> InstallMarketplaceWithPrerequisitesAsync(CancellationToken token)
    {
        if (!File.Exists(ResolveExecutable()))
        {
            ProcessResult cli = await InstallAsync(token).ConfigureAwait(false);
            if (!cli.Success) return cli;
        }
        return await InstallMarketplaceAsync(token).ConfigureAwait(false);
    }

    // Strict SHA parsing is shared by the offline smoke test, so upstream
    // execution cannot silently fall back to a moving 'main' script.
    internal static bool IsValidGitHubCommit(string? sha)
    {
        if (RustNativeCore.TrySpicetifyIsValidGitHubCommit(sha, out bool isValid))
            return isValid;
        return sha is { Length: 40 } && sha.All(Uri.IsHexDigit);
    }

    internal static bool IsValidMarketplaceInstaller(byte[] script)
    {
        if (RustNativeCore.TrySpicetifyIsValidMarketplaceInstaller(script, out bool isValid))
            return isValid;
        return script.Length is >= 64 and <= 524288 && !script.Contains((byte)0);
    }

    private static async Task<(string Commit, byte[] Script)> DownloadPinnedMarketplaceInstallerAsync(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var commitRequest = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/spicetify/marketplace/commits/main");
        commitRequest.Headers.UserAgent.ParseAdd("SpankyhoOptimizer/MarketplaceInstaller");
        using var commitResponse = await SpotifyHttp.SendAsync(commitRequest, timeout.Token).ConfigureAwait(false);
        commitResponse.EnsureSuccessStatusCode();
        await using var commitStream = await commitResponse.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var commitJson = await JsonDocument.ParseAsync(commitStream, cancellationToken: timeout.Token).ConfigureAwait(false);
        string? sha = commitJson.RootElement.GetProperty("sha").GetString();
        if (!IsValidGitHubCommit(sha))
            throw new InvalidDataException("GitHub nevrátil ověřitelný commit Marketplace.");

        string url = "https://raw.githubusercontent.com/spicetify/marketplace/" + sha + "/resources/install.ps1";
        using var scriptResponse = await SpotifyHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        scriptResponse.EnsureSuccessStatusCode();
        if (scriptResponse.Content.Headers.ContentLength > 524288)
            throw new InvalidDataException("Instalační skript Marketplace překračuje bezpečný limit.");
        await using var input = await scriptResponse.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > 524288)
                throw new InvalidDataException("Instalační skript Marketplace překračuje bezpečný limit.");
            memory.Write(buffer, 0, read);
        }
        byte[] script = memory.ToArray();
        if (!IsValidMarketplaceInstaller(script))
            throw new InvalidDataException("Marketplace installer nebyl platný PowerShell text.");
        LogService.Info("spicetify", "MARKETPLACE_SCRIPT_PINNED commit=" + sha[..12] +
            " sha256=" + Convert.ToHexString(SHA256.HashData(script)) + " bytes=" + script.Length);
        return (sha, script);
    }


}
