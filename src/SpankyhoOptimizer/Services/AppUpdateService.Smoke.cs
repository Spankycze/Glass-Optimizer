using System;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    internal static string RunDownloadPathSafetySmoke()
    {
        string good = InstallerDownloadPath("16.114.58");
        string expected = Path.Combine(UpdatesRoot, "Spankyho_Optimizer_16_114_58_Setup.exe");
        if (!string.Equals(good, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Valid update filename changed.");

        string[] invalid =
        {
            "../outside", @"..\\..\\outside", "16.114.58/../outside",
            "16.114.58.exe", "16..114", "", "16.114.58 ", "1.2.3.4.5"
        };
        foreach (string version in invalid)
        {
            bool rejected = false;
            try { _ = InstallerDownloadPath(version); }
            catch (InvalidDataException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException(
                    $"Unsafe update version was accepted: '{version}'.");
        }
        return "UPDATE_DOWNLOAD_PATH_SMOKE_OK accepted=1 rejected=8 writes=0";
    }

    // The cached release is what the updater falls back to when GitHub stops
    // answering, so both directions are proven here without any network call:
    // a newer official release is still offered and a doctored file never is.
    internal static string RunGithubReleaseCacheSmoke()
    {
        string? previous = File.Exists(GithubReleaseCachePath) ? File.ReadAllText(GithubReleaseCachePath) : null;
        try
        {
            static string OfficialUrl(string version) =>
                $"https://github.com/Spankycze/Glass-Optimizer/releases/download/v{version}/{GithubInstallerName}";
            static AppUpdateManifest GitHubRelease(string version)
            {
                string url = OfficialUrl(version);
                return new AppUpdateManifest(version, url, new string('a', 64), null, url, "GITHUB-ASSET-SHA256");
            }
            string Serialize(GithubReleaseCache cache) =>
                JsonSerializer.Serialize(cache, OptimizerJsonContext.Default.GithubReleaseCache);

            File.WriteAllText(GithubReleaseCachePath,
                Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, GitHubRelease("99.0.0"))));
            AppUpdateCheck? newer = TryGithubReleaseCheckFromCache();
            if (newer == null || !newer.Available || newer.Manifest?.Version != "99.0.0")
                throw new InvalidOperationException("Newer cached GitHub release was not offered.");

            File.WriteAllText(GithubReleaseCachePath,
                Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, GitHubRelease(CurrentVersion))));
            AppUpdateCheck? same = TryGithubReleaseCheckFromCache();
            if (same == null || same.Available)
                throw new InvalidOperationException("Installed version was offered as an update.");

            string foreign = "https://example.com/" + GithubInstallerName;
            AppUpdateManifest[] tampered =
            {
                GitHubRelease("99.0.1") with { Sha256 = "not-a-digest" },
                new("99.0.2", foreign, new string('a', 64), null, foreign, "GITHUB-ASSET-SHA256"),
                GitHubRelease("99.0.3") with { Signature = null },
                GitHubRelease("99.0.4") with { SignatureAlgorithm = "RSA-PSS-SHA256" },
            };
            foreach (AppUpdateManifest manifest in tampered)
            {
                File.WriteAllText(GithubReleaseCachePath,
                    Serialize(new GithubReleaseCache(DateTimeOffset.UtcNow, manifest)));
                if (TryGithubReleaseCheckFromCache() != null)
                    throw new InvalidOperationException(
                        "Tampered GitHub release cache was accepted: " + manifest.Version);
            }

            File.WriteAllText(GithubReleaseCachePath, Serialize(new GithubReleaseCache(
                DateTimeOffset.UtcNow - GithubReleaseCacheMaxAge - TimeSpan.FromDays(2), GitHubRelease("99.0.5"))));
            if (TryGithubReleaseCheckFromCache() != null)
                throw new InvalidOperationException("Expired GitHub release cache was accepted.");

            return "UPDATE_GITHUB_CACHE_SMOKE_OK newer=1 current=1 rejected=5 network=0";
        }
        finally
        {
            try
            {
                if (previous == null) { if (File.Exists(GithubReleaseCachePath)) File.Delete(GithubReleaseCachePath); }
                else File.WriteAllText(GithubReleaseCachePath, previous);
            }
            catch { }
        }
    }

    internal static void RunRetentionSmoke()
    {
        LogService.Info("update", RunDownloadPathSafetySmoke());
        LogService.Info("update", RunGithubReleaseCacheSmoke());
        Directory.CreateDirectory(UpdatesRoot);
        string id = Guid.NewGuid().ToString("N");
        string oldExe = Path.Combine(UpdatesRoot, $"smoke-old-{id}.exe");
        string oldPart = Path.Combine(UpdatesRoot, $"smoke-old-{id}.part");
        string keepExe = Path.Combine(UpdatesRoot, $"smoke-keep-{id}.exe");
        try
        {
            File.WriteAllText(oldExe, "old");
            File.WriteAllText(oldPart, "part");
            File.WriteAllText(keepExe, "keep");
            File.SetLastWriteTimeUtc(oldExe, DateTime.UtcNow - TimeSpan.FromDays(30));
            File.SetLastWriteTimeUtc(oldPart, DateTime.UtcNow - TimeSpan.FromDays(2));
            File.SetLastWriteTimeUtc(keepExe, DateTime.UtcNow);

            PruneDownloads(keepExe);

            if (File.Exists(oldExe)) throw new InvalidOperationException("Expired update installer was not pruned.");
            if (File.Exists(oldPart)) throw new InvalidOperationException("Expired partial update was not pruned.");
            if (!File.Exists(keepExe)) throw new InvalidOperationException("Preserved update installer was pruned.");
            Version? assemblyVersion = typeof(AppUpdateService).Assembly.GetName().Version;
            if (assemblyVersion == null || CurrentVersion != $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(0, assemblyVersion.Build)}")
                throw new InvalidOperationException("Runtime update version does not match assembly version.");
            // Public marketing version is deliberately two-part; full
            // assembly identity stays monotonic for updater/downgrade checks.
            if (RuntimeVersionInfo.PublicVersion(typeof(AppUpdateService).Assembly) !=
                    $"{assemblyVersion.Major}.{assemblyVersion.Minor}" ||
                RuntimeVersionInfo.PublicVersion(CurrentVersion) !=
                    $"{assemblyVersion.Major}.{assemblyVersion.Minor}" ||
                RuntimeVersionInfo.PublicVersion("16.114.263") != "16.114" ||
                !IsNewerVersion("16.115.0", "16.114.262"))
                throw new InvalidOperationException("Public/internal version separation regression.");
            if (!IsNewerVersion("16.100.0", "15.4.1493") ||
                !IsNewerVersion("16.100.1", "16.100.0") ||
                IsNewerVersion("16.100.0", "16.100.0") ||
                IsNewerVersion("15.4.1493", "16.100.0") ||
                IsNewerVersion("invalid", "16.100.0"))
                throw new InvalidOperationException("Update version ordering regression.");

            LogService.Info("update", $"UPDATE_RETENTION_SMOKE_OK version={CurrentVersion}");
        }
        finally
        {
            try { if (File.Exists(oldExe)) File.Delete(oldExe); } catch { }
            try { if (File.Exists(oldPart)) File.Delete(oldPart); } catch { }
            try { if (File.Exists(keepExe)) File.Delete(keepExe); } catch { }
        }
    }
}
