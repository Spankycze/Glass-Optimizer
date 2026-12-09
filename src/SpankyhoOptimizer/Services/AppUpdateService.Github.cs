using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    public static async Task<AppUpdateCheck> CheckOfficialGithubAsync(CancellationToken token = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, GithubApiUrl);
            request.Headers.UserAgent.ParseAdd("Glass-Optimizer-Updater/1.0");
            using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using JsonDocument release = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
            JsonElement root = release.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("tag_name", out JsonElement tagEl) ||
                tagEl.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("GitHub release neobsahuje platný tag_name.");
            string tag = tagEl.GetString() ?? string.Empty;
            string version = tag.TrimStart('v', 'V');
            if (!Version.TryParse(version, out _)) throw new InvalidDataException("GitHub release má neplatnou verzi.");

            string? installerUrl = null;
            string? sha256 = null;
            if (!root.TryGetProperty("assets", out JsonElement assetsEl) ||
                assetsEl.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("GitHub release neobsahuje seznam assets.");
            foreach (JsonElement asset in assetsEl.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                string name = asset.TryGetProperty("name", out JsonElement nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString() ?? string.Empty
                    : string.Empty;
                string url = asset.TryGetProperty("browser_download_url", out JsonElement urlEl) && urlEl.ValueKind == JsonValueKind.String
                    ? urlEl.GetString() ?? string.Empty
                    : string.Empty;
                if (name.Equals(GithubInstallerName, StringComparison.OrdinalIgnoreCase))
                {
                    installerUrl = url;
                    if (asset.TryGetProperty("digest", out JsonElement digest) &&
                        digest.ValueKind == JsonValueKind.String)
                    {
                        string value = digest.GetString() ?? string.Empty;
                        if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                            sha256 = value["sha256:".Length..];
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(installerUrl) || string.IsNullOrWhiteSpace(sha256) ||
                !InstallerUrlIsOfficial(installerUrl))
                throw new InvalidDataException("GitHub release neobsahuje installer s SHA-256 digestem.");

            var manifest = new AppUpdateManifest(
                version,
                installerUrl,
                sha256,
                root.TryGetProperty("body", out JsonElement body) ? body.GetString() : null,
                installerUrl,
                "GITHUB-ASSET-SHA256");
            SaveGithubReleaseCache(manifest);
            bool available = IsNewerVersion(manifest.Version, CurrentVersion);
            return new(true, available, CurrentVersion, manifest,
                available ? $"Dostupná oficiální verze {RuntimeVersionInfo.PublicVersion(version)} z GitHubu." : "Používáš aktuální verzi.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Closing the window is not a failed update check; reporting it as
            // one used to put a bogus error into the log on every shutdown.
            return new(false, false, CurrentVersion, null, "Kontrola aktualizace byla zrušena.");
        }
        catch (Exception ex)
        {
            // Only an unreachable GitHub may be answered from the cache. A
            // response this code cannot read must stay an error, or a changed
            // release contract would hide behind a stale answer for weeks.
            AppUpdateCheck? cached = IsTransportFailure(ex) ? TryGithubReleaseCheckFromCache() : null;
            if (cached != null)
            {
                LogService.Info("update", $"GITHUB_RELEASE_CHECK_FALLBACK_CACHE reason={ex.GetType().Name}");
                return cached;
            }
            LogService.Error("update", "GitHub update check failed", ex);
            return new(false, false, CurrentVersion, null, "Kontrola GitHub aktualizace selhala: " + ex.Message);
        }
    }

    private static bool IsTransportFailure(Exception ex) =>
        ex is HttpRequestException or TimeoutException or OperationCanceledException
            or System.Net.Sockets.SocketException;

    private static void SaveGithubReleaseCache(AppUpdateManifest manifest) =>
        WriteGithubReleaseCache(new GithubReleaseCache(DateTimeOffset.UtcNow, manifest));

    private static void WriteGithubReleaseCache(GithubReleaseCache cache)
    {
        try
        {
            AtomicFileService.WriteText(GithubReleaseCachePath,
                JsonSerializer.Serialize(cache, OptimizerJsonContext.Default.GithubReleaseCache));
        }
        catch (Exception ex)
        {
            // The live answer is already in hand; losing the offline copy may
            // hurt a later run but must never invalidate this one.
            LogService.Error("update", "GitHub release cache save failed", ex);
        }
    }

    internal static AppUpdateCheck? TryGithubReleaseCheckFromCache()
    {
        try
        {
            GithubReleaseCache cache = SelfHealingJsonService.ReadOrDefault(
                GithubReleaseCachePath, static () => null!,
                OptimizerJsonContext.Default.GithubReleaseCache, "update");
            if (cache?.Manifest == null) return null;
            TimeSpan age = DateTimeOffset.UtcNow - cache.FetchedUtc;
            if (age < TimeSpan.Zero || age > GithubReleaseCacheMaxAge) return null;
            AppUpdateManifest manifest = cache.Manifest;
            // Re-run the whole official-release binding, not just the shape of the
            // file: a cached manifest is only as good as the rule that accepted it.
            if (!IsGithubManifest(manifest) || !Version.TryParse(manifest.Version, out _)) return null;
            bool available = IsNewerVersion(manifest.Version, CurrentVersion);
            LogService.Info("update",
                $"GITHUB_RELEASE_CACHE_USED ageMinutes={(int)Math.Round(age.TotalMinutes)} version={manifest.Version} available={available}");
            return new(true, available, CurrentVersion, manifest,
                available ? $"Dostupná oficiální verze {RuntimeVersionInfo.PublicVersion(manifest.Version)} z GitHubu." : "Používáš aktuální verzi.");
        }
        catch (Exception ex)
        {
            LogService.Error("update", "GitHub release cache check failed", ex);
            return null;
        }
    }
}
