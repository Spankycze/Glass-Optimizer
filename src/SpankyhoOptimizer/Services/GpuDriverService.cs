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

public sealed record GpuDriverInfo(string Name, string Vendor, string RawVersion, string DisplayVersion, DateTime? DriverDate);
public sealed record DriverReleaseInfo(string Source, string Version, string DownloadUrl, string DetailsUrl, bool Community, string Notes);
public sealed record DriverDownloadProgress(long Received, long? Total)
{
    public int Percent => Total.GetValueOrDefault() > 0 ? (int)Math.Clamp(Received * 100 / Total!.Value, 0, 100) : -1;
}

public static partial class GpuDriverService
{
    [GeneratedRegex(@"Latest release:</u>\s*RTX\s*(?<ver>\d{3}\.\d{2})\s*Exostenza", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ExostenzaLatestRegex();

    [GeneratedRegex(@"Exostenza Edition[^<]*RTX\s*(?<ver>\d{3}\.\d{2})", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ExostenzaFallbackRegex();

    [GeneratedRegex(@"href=""(?<href>[^""]*post-\d+)""[^>]*>To download click here", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex ExostenzaDownloadLinkRegex();

    [GeneratedRegex(@"[^A-Za-z0-9_-]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex NonSafeSourceCharsRegex();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private static readonly HashSet<string> KnownGpuInstallerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup", "setup64", "NVIDIA Installer", "NVIDIA Web Helper", "NVCleanstall"
    };

    private static readonly object DetectionCacheLock = new();
    private static readonly SemaphoreSlim DetectionGate = new(1, 1);
    private static readonly object InstallerLaunchLock = new();
    private static DateTime _lastInstallerLaunchUtc;
    private static string _lastInstallerPath = string.Empty;
    private static Task<GpuDriverInfo?>? _persistentWarmFlight;
    // Only a genuinely running disk read may be shared. A completed Task
    // must never become a second cache with an unbounded lifetime.
    private static Task<GpuDriverInfo?> ReuseOrStartPersistentWarmFlight(
        Task<GpuDriverInfo?>? flight, Func<Task<GpuDriverInfo?>> start) =>
        flight is { IsCompleted: false } ? flight : start();

    internal static string RunGpuPersistentWarmFlightPolicySmoke()
    {
        int starts = 0;
        var pending = new TaskCompletionSource<GpuDriverInfo?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<GpuDriverInfo?> Start()
        {
            starts++;
            return pending.Task;
        }
        var shared = ReuseOrStartPersistentWarmFlight(null, Start);
        if (!ReferenceEquals(shared, pending.Task) || starts != 1 ||
            !ReferenceEquals(ReuseOrStartPersistentWarmFlight(shared, Start), shared) ||
            starts != 1)
            throw new InvalidOperationException("Concurrent GPU persisted reads were not deduplicated.");

        pending.SetResult(null); // Missing cache must not stay cached forever.
        Task<GpuDriverInfo?> Success() => Task.FromResult<GpuDriverInfo?>(
            new GpuDriverInfo("Test GPU", "Test", "1", "1", null));
        var recovered = ReuseOrStartPersistentWarmFlight(shared, Success);
        if (ReferenceEquals(recovered, shared) || recovered.Result?.Name != "Test GPU")
            throw new InvalidOperationException("Completed missing GPU flight was incorrectly reused.");
        var newRead = ReuseOrStartPersistentWarmFlight(recovered, Start);
        if (!ReferenceEquals(newRead, pending.Task) || starts != 2)
            throw new InvalidOperationException("Completed successful GPU flight was incorrectly reused.");
        var faulted = Task.FromException<GpuDriverInfo?>(new IOException("test only"));
        if (ReferenceEquals(ReuseOrStartPersistentWarmFlight(faulted, Success), faulted))
            throw new InvalidOperationException("Faulted GPU flight was incorrectly reused.");
        var canceled = Task.FromCanceled<GpuDriverInfo?>(new CancellationToken(true));
        if (ReferenceEquals(ReuseOrStartPersistentWarmFlight(canceled, Success), canceled))
            throw new InvalidOperationException("Canceled GPU flight was incorrectly reused.");
        return "GPU_PERSISTENT_FLIGHT_POLICY_SMOKE_OK concurrentDedup=true completedMissRefresh=true completedHitRefresh=true faultRetry=true cancelRetry=true diskUnchanged=true";
    }
    private static GpuDriverInfo? _gpuCache;
    private static DateTime _gpuCacheAt;
    private static long _detectionCacheGeneration;
    public static long DetectionCacheGeneration => Interlocked.Read(ref _detectionCacheGeneration);
    public const string NvidiaDriversUrl = "https://www.nvidia.com/en-us/drivers/";
    public const string AmdDriversUrl = "https://www.amd.com/en/support/download/drivers.html";
    public const string IntelDriversUrl = "https://www.intel.com/content/www/us/en/download-center/home.html";
    public const string ExostenzaThreadUrl = "https://forums.guru3d.com/threads/exostenza-edition%E2%84%A2-rtx-616-92-back-catalogue-de-bloat-benchmarks.452356/";
    public static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer", "DriverCache");
    public static async Task<GpuDriverInfo?> TryWarmPersistentDetectionCacheAsync(CancellationToken token = default)
    {
        long generation = DetectionCacheGeneration;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Task<GpuDriverInfo?> flight;
        lock (DetectionCacheLock)
        {
            if (_gpuCache != null && DateTime.UtcNow - _gpuCacheAt < TimeSpan.FromMinutes(10))
                return _gpuCache;

            // Expired memory state must force a fresh disk TTL check.
            // Completed success/miss/fault flights cannot be reused forever.
            // A still-running flight is shared across concurrent callers.
            flight = _persistentWarmFlight = ReuseOrStartPersistentWarmFlight(
                _persistentWarmFlight, () => Task.Run(() =>
                    PersistentHardwareCacheService.TryReadMachineStable<GpuDriverInfo>("gpu-primary", TimeSpan.FromDays(1), out var cached)
                        ? cached
                        : null));
            // Capture the owned Task in this same lock. Reading the shared
            // field in a later lock can pick up another caller's new flight.
        }
        var persisted = await flight.WaitAsync(token).ConfigureAwait(false);

        lock (DetectionCacheLock)
        {
            // PnP invalidation may arrive after the disk await and before
            // publishing. The generation check and publication must be atomic.
            if (generation != DetectionCacheGeneration) return null;
            if (persisted != null)
            {
                _gpuCache = persisted;
                _gpuCacheAt = DateTime.UtcNow;
            }
        }
        LogService.Info("performance", $"GPU_PERSISTENT_CACHE_READ hit={persisted != null} ms={sw.ElapsedMilliseconds}");
        return persisted;
    }


    private static string ExostenzaCleanupMarkerPath => Path.Combine(CacheDir, "exostenza-cleanup.pending");
    public static bool HasPendingExostenzaCleanup => File.Exists(ExostenzaCleanupMarkerPath);


}
