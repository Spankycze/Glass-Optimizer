using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Management;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{
    public static void MarkExostenzaCleanupPending(string version)
    {
        try
        {
            Directory.CreateDirectory(CacheDir);
            File.WriteAllText(ExostenzaCleanupMarkerPath, version + Environment.NewLine + DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex) { LogService.Error("drivers", "Exostenza cleanup marker failed", ex); }
    }

    public static async Task<string?> ReconcilePendingExostenzaAsync(CancellationToken token = default)
    {
        return await ReconcilePendingExostenzaAsyncPhase(token);
    }

    public static async Task<string?> MonitorPendingExostenzaAsync(string expectedVersion, CancellationToken token = default)
    {
        string? last = null;
        for (int i = 0; i < 12; i++)
        {
            token.ThrowIfCancellationRequested();
            if (i > 0) await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            last = await ReconcilePendingExostenzaAsync(token).ConfigureAwait(false);
            string? pending = TryGetPendingExostenzaVersion();
            if (string.IsNullOrWhiteSpace(pending))
            {
                LogService.Info("drivers", $"EXOSTENZA_MONITOR_DONE expected={expectedVersion} state={last ?? "none"}");
                return last;
            }
        }

        LogService.Info("drivers", $"EXOSTENZA_MONITOR_TIMEOUT expected={expectedVersion} state={last ?? "pending"}");
        return last;
    }

    public static void CleanupExostenzaCache(string? keepVersion = null, bool removeCurrentVersion = false)
    {
        try
        {
            if (!Directory.Exists(CacheDir)) return;
            foreach (string file in Directory.EnumerateFiles(CacheDir, "Exostenza_Edition_*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                bool isCurrent = !string.IsNullOrWhiteSpace(keepVersion) && name.Contains("_" + keepVersion, StringComparison.OrdinalIgnoreCase);
                if (!isCurrent || removeCurrentVersion)
                    try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            string extractedRoot = Path.Combine(CacheDir, "Extracted");
            if (!Directory.Exists(extractedRoot)) return;
            foreach (string dir in Directory.EnumerateDirectories(extractedRoot, "Exostenza_Edition_*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(dir);
                bool isCurrent = !string.IsNullOrWhiteSpace(keepVersion) && name.Contains("_" + keepVersion, StringComparison.OrdinalIgnoreCase);
                if (!isCurrent || removeCurrentVersion)
                    try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) { LogService.Error("drivers", "Exostenza cache cleanup failed", ex); }
    }

    private static async Task<string> DownloadCoreAsync(DriverReleaseInfo release, IProgress<DriverDownloadProgress>? progress, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl)) throw new InvalidOperationException("Pro tento zdroj není k dispozici přímý download.");
        // A malformed row in the upstream listing must answer with the same
        // "no direct download" contract as the empty-URL guard above, not with
        // a raw UriFormatException thrown before the first HTTP call — and
        // before the cache directory is even created.
        if (!Uri.TryCreate(release.DownloadUrl, UriKind.Absolute, out var releaseUri) ||
            (releaseUri.Scheme != Uri.UriSchemeHttps && releaseUri.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("Pro tento zdroj není k dispozici přímý download.");
        Directory.CreateDirectory(CacheDir);
        string ext = Path.GetExtension(releaseUri.AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".bin";
        string safeSource = TrySanitizeSource(release.Source);
        string basePath = Path.Combine(CacheDir, $"{safeSource}_{release.Version}{ext}");
        string? cached = TryGetCachedPackage(release);
        if (cached != null)
        {
            var cachedInfo = new FileInfo(cached);
            progress?.Report(new DriverDownloadProgress(cachedInfo.Length, cachedInfo.Length));
            LogService.Info("drivers", "Using cached package: " + Path.GetFileName(cached));
            return cached;
        }

        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try { return await DownloadAttemptAsync(release.DownloadUrl, basePath, progress, token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex; LogService.Error("drivers", $"Download attempt {attempt}/3 failed: {release.Source} {release.Version}", ex);
                if (attempt < 3) await Task.Delay(TimeSpan.FromSeconds(attempt * 2), token);
            }
        }
        throw new InvalidOperationException("Stažení ovladače selhalo po 3 pokusech.", last);
    }


    public static void LaunchInstaller(string path, string? arguments = null)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Instalační soubor nebyl nalezen.", path);
        string fullPath = Path.GetFullPath(path);
        lock (InstallerLaunchLock)
        {
            bool sameRecent = string.Equals(_lastInstallerPath, fullPath, StringComparison.OrdinalIgnoreCase) &&
                              DateTime.UtcNow - _lastInstallerLaunchUtc < TimeSpan.FromMinutes(2);
            bool knownInstallerRunning = IsKnownGpuInstallerRunning();
            if (sameRecent || knownInstallerRunning)
                throw new InvalidOperationException("GPU instalátor už běží nebo byl právě spuštěn. Další instance nebyla otevřena.");

            using var started = Process.Start(new ProcessStartInfo(fullPath, arguments ?? string.Empty)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(fullPath)!
            });
            if (started == null) throw new InvalidOperationException("Instalátor ovladače se nepodařilo spustit.");
            _lastInstallerPath = fullPath;
            _lastInstallerLaunchUtc = DateTime.UtcNow;
            LogService.Info("drivers", "GPU_INSTALLER_LAUNCH_SINGLE_INSTANCE path=" + Path.GetFileName(fullPath));
        }
    }


}
