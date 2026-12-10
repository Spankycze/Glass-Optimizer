using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class GpuDriverService
{
    public static async Task<GpuDriverInfo?> DetectPrimaryGpuAsync(CancellationToken token = default, bool forceRefresh = false)
    {
        long generation = DetectionCacheGeneration;
        lock (DetectionCacheLock)
        {
            if (!forceRefresh && _gpuCache != null && DateTime.UtcNow - _gpuCacheAt < TimeSpan.FromMinutes(10))
                return _gpuCache;
        }
        if (!forceRefresh)
        {
            var persisted = await TryWarmPersistentDetectionCacheAsync(token).ConfigureAwait(false);
            if (generation != DetectionCacheGeneration) return null;
            if (persisted != null) return persisted;
        }
        await DetectionGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (generation != DetectionCacheGeneration) return null;
            lock (DetectionCacheLock)
            {
                if (!forceRefresh && _gpuCache != null && DateTime.UtcNow - _gpuCacheAt < TimeSpan.FromMinutes(10))
                    return _gpuCache;
            }
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var drivers = RustNativeCore.TryGetDeviceInventory("Display", token)
                    ?? RustNativeCore.TryGetDriverInventory(token);
                if (drivers == null) return null;
                foreach (var item in drivers)
                {
                    token.ThrowIfCancellationRequested();
                    if (!item.DeviceClass.Equals("Display", StringComparison.OrdinalIgnoreCase) ||
                        item.ErrorCode != 0 || string.IsNullOrWhiteSpace(item.Name) ||
                        item.Name.Contains("Microsoft Basic Display", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string name = item.Name.Trim();
                    string raw = string.IsNullOrWhiteSpace(item.Version) ? "?" : item.Version.Trim();
                    string vendor = name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" :
                        name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? "AMD" :
                        name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" :
                        string.IsNullOrWhiteSpace(item.Manufacturer) ? "Unknown" : item.Manufacturer.Trim();
                    DateTime? date = null;
                    if (item.DateFileTime > 0)
                    {
                        try { date = DateTime.FromFileTimeUtc(item.DateFileTime).ToLocalTime(); }
                        catch (ArgumentOutOfRangeException) { }
                    }
                    return new GpuDriverInfo(name, vendor, raw, NormalizeVersion(vendor, raw), date);
                }
                return null;
            }, token).ConfigureAwait(false);
            if (result == null) return null;
            lock (DetectionCacheLock)
            {
                if (generation != DetectionCacheGeneration) return null;
                // Commit both caches under the same lock that PnP invalidation
                // uses, so an old scan cannot restore a removed cache file.
                PersistentHardwareCacheService.WriteMachineStable("gpu-primary", result);
                _gpuCache = result;
                _gpuCacheAt = DateTime.UtcNow;
            }
            return result;
        }
        finally { DetectionGate.Release(); }
    }

    public static void InvalidateDetectionCache()
    {
        lock (DetectionCacheLock)
        {
            Interlocked.Increment(ref _detectionCacheGeneration);
            _gpuCache = null;
            _gpuCacheAt = default;
            _persistentWarmFlight = null;
            // Same critical section as scan publish and its disk commit.
            PersistentHardwareCacheService.Remove("gpu-primary");
        }
    }

    public static string NormalizeVersion(string vendor, string raw)
    {
        if (!vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase)) return raw;
        if (RustNativeCore.TryNormalizeNvidiaVersion(raw, out string nativeVersion)) return nativeVersion;
        string digits = new string(raw.Where(char.IsDigit).ToArray());
        if (digits.Length < 5) return raw;
        string tail = digits[^5..];
        return tail[..3] + "." + tail[3..];
    }

    public static async Task<DriverReleaseInfo?> CheckOfficialAsync(GpuDriverInfo gpu, CancellationToken token = default)
    {
        string cacheKey = "official:" + gpu.Vendor + ":" + gpu.Name;
        if (DriverReleaseCacheService.TryGet(cacheKey, out var cached)) return cached;
        if (!gpu.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase)) return DriverReleaseCacheService.Set(cacheKey, null);
        if (!gpu.Name.Contains("RTX 3060 Ti", StringComparison.OrdinalIgnoreCase)) return null;
        const string url = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=112&pfid=895&osID=57&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1";
        using var response = await Http.GetAsync(url, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        // The NVIDIA toolkit answers a lookup it cannot serve by omitting IDS, by
        // setting it to null, or by returning an empty array, and it can rename a
        // field without changing the status code. GetProperty("IDS")[0] threw
        // InvalidOperationException / IndexOutOfRangeException for those shapes, which
        // the driver center then shows the user verbatim as a framework message,
        // instead of the "automatická kontrola není dostupná" answer this method
        // already returns for an unsupported model. Absent or unusable data now
        // keeps that contract; nothing is cached, so a later retry can succeed.
        if (!doc.RootElement.TryGetProperty("IDS", out JsonElement ids) ||
            ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0 ||
            ids[0].ValueKind != JsonValueKind.Object ||
            !ids[0].TryGetProperty("downloadInfo", out JsonElement info) ||
            info.ValueKind != JsonValueKind.Object ||
            !info.TryGetProperty("Version", out JsonElement versionElement) ||
            versionElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(versionElement.GetString()) ||
            !info.TryGetProperty("DownloadURL", out JsonElement downloadElement) ||
            downloadElement.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(downloadElement.GetString()))
            return null;
        string version = versionElement.GetString()!;
        string download = downloadElement.GetString()!;
        return DriverReleaseCacheService.Set(cacheKey, new DriverReleaseInfo("NVIDIA Official", version, download, NvidiaDriversUrl, false, "Game Ready DCH WHQL"));
    }

    public static string GetOfficialPage(GpuDriverInfo gpu) => gpu.Vendor switch
    {
        "NVIDIA" => NvidiaDriversUrl,
        "AMD" => AmdDriversUrl,
        "Intel" => IntelDriversUrl,
        _ => string.Empty
    };

    public static async Task<DriverReleaseInfo?> CheckExostenzaAsync(CancellationToken token = default)
    {
        const string cacheKey = "exostenza:latest";
        if (DriverReleaseCacheService.TryGet(cacheKey, out var cached)) return cached;
        DriverReleaseInfo? release;
        try
        {
            string html = await Http.GetStringAsync(ExostenzaThreadUrl, token);
            var vm = ExostenzaLatestRegex().Match(html);
            if (!vm.Success) vm = ExostenzaFallbackRegex().Match(html);
            string version = vm.Success ? vm.Groups["ver"].Value : "?";
            var pm = ExostenzaDownloadLinkRegex().Match(html);
            string details = pm.Success ? MakeAbsoluteGuru3d(pm.Groups["href"].Value) : ExostenzaThreadUrl;
            release = new DriverReleaseInfo("Exostenza Edition", version, string.Empty, details, true,
                "Community de-bloated NVIDIA package z Guru3D. Není podporovaný NVIDIA.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            // Guru3D sits behind a CDN that blocks visits transiently. A blocked
            // page is an unavailable third-party source, not an application
            // failure, and the cache keeps the next start from hammering it.
            LogService.Info("drivers", $"EXOSTENZA_SOURCE_UNAVAILABLE {ex.Message}");
            release = null;
        }
        catch (OperationCanceledException ex)
        {
            // HttpClient signals its own timeout this way; the thread is just as
            // unavailable then, and the wait must not be repeated per navigation.
            LogService.Info("drivers", $"EXOSTENZA_SOURCE_TIMEOUT {ex.Message}");
            release = null;
        }
        return DriverReleaseCacheService.Set(cacheKey, release);
    }

    private static string MakeAbsoluteGuru3d(string href)
    {
        if (RustNativeCore.TryMakeAbsoluteGuru3d(href, out string nativeUrl)) return nativeUrl;
        if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return href;
        return "https://forums.guru3d.com" + (href.StartsWith('/') ? href : "/" + href);
    }

    public static bool IsNewer(string candidate, string installed)
    {
        if (Version.TryParse(candidate, out var c) && Version.TryParse(installed, out var i))
            return RustNativeCore.TryCompareGpuVersions(c, i, out bool newer) ? newer : c > i;
        return !string.Equals(candidate, installed, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsExostenzaCompatible(GpuDriverInfo? gpu)
    {
        if (gpu is null) return false;
        // The core holds the two needles, so an accented device name is the same
        // answer here and there; text it cannot read keeps the rule below.
        if (RustNativeCore.TryReadGpuSupportsExostenza(gpu.Vendor, gpu.Name, out bool native))
            return native;
        return gpu.Vendor.Equals("NVIDIA", StringComparison.OrdinalIgnoreCase) &&
            gpu.Name.Contains("RTX", StringComparison.OrdinalIgnoreCase);
    }

    public static Task<string> DownloadAsync(DriverReleaseInfo release, IProgress<DriverDownloadProgress>? progress = null, CancellationToken token = default) =>
        OperationCoordinator.RunExclusiveAsync("gpu-download", ct => DownloadCoreAsync(release, progress, ct), TimeSpan.FromMinutes(20), token);

    private static string TrySanitizeSource(string source) =>
        RustNativeCore.TrySanitizeReleaseSource(source, out string nativeName)
            ? nativeName
            : NonSafeSourceCharsRegex().Replace(source, "_");

    public static string? TryGetCachedPackage(DriverReleaseInfo release)
    {
        try
        {
            if (!Directory.Exists(CacheDir)) return null;
            string safeSource = TrySanitizeSource(release.Source);
            string prefix = safeSource + "_" + release.Version;
            return Directory.EnumerateFiles(CacheDir, prefix + ".*")
                .Where(x => !x.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
                .Where(x =>
                {
                    try { return new FileInfo(x).Length > 1024 * 1024; }
                    catch { return false; }
                })
                .OrderByDescending(x => new FileInfo(x).LastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static string RunExostenzaCacheReuseSmoke()
    {
        Directory.CreateDirectory(CacheDir);
        const string version = "999.99-smoke";
        var release = new DriverReleaseInfo(
            "Exostenza Edition", version, "https://example.invalid/smoke.rar",
            ExostenzaThreadUrl, true, "smoke");
        string file = Path.Combine(CacheDir, $"Exostenza_Edition_{version}.rar");
        string partial = file + ".partial";
        try
        {
            File.WriteAllBytes(file, new byte[(1024 * 1024) + 4096]);
            File.WriteAllBytes(partial, new byte[(1024 * 1024) + 8192]);
            string? found = TryGetCachedPackage(release);
            if (!string.Equals(found, file, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Exostenza cache reuse nevrátil hotový balík nebo použil .partial.");
            return "EXOSTENZA_CACHE_REUSE_SMOKE_OK file=" + Path.GetFileName(found);
        }
        finally
        {
            try { File.Delete(file); } catch { }
            try { File.Delete(partial); } catch { }
        }
    }

    public static bool IsKnownGpuInstallerRunning()
    {
        try
        {
            var native = RustNativeCore.TryGetNamedProcessAggregate(
                KnownGpuInstallerNames, includeCounters: false);
            return native is null || native.Any(process => process.Count > 0);
        }
        catch { return true; }
    }

    public static string? TryGetPendingExostenzaVersion()
    {
        try
        {
            if (!File.Exists(ExostenzaCleanupMarkerPath)) return null;
            string[] lines = File.ReadAllLines(ExostenzaCleanupMarkerPath);
            if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0])) return null;
            if (IsKnownGpuInstallerRunning()) return lines[0].Trim();
            if (lines.Length > 1 && DateTime.TryParse(lines[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime markedUtc) &&
                DateTime.UtcNow - markedUtc.ToUniversalTime() < TimeSpan.FromMinutes(10))
                return lines[0].Trim();
            return null;
        }
        catch (Exception ex)
        {
            LogService.Error("drivers", "Exostenza pending-state read failed", ex);
            return null;
        }
    }
}
