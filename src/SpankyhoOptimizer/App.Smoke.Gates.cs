using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private static async Task RunSmokeGateAsync(string gate, Func<Task> action)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await action();
        sw.Stop();
        LogService.Info("release-smoke", $"{gate}_OK ms={sw.ElapsedMilliseconds}");
    }

    private static async Task RunMachineStableMemoryCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("MACHINE_STABLE_MEMORY_CACHE_SMOKE", () =>
        {
            PersistentHardwareCacheService.RunMachineStableMemoryCacheSmoke();
            return Task.CompletedTask;
        });
    }

    private static async Task RunHardwareIdentitySmokeGateAsync()
    {
        await RunSmokeGateAsync("HARDWARE_IDENTITY_SMOKE", async () =>
        {
            var fresh = await SystemInfoService.GetSnapshotAsync(forceRefresh: true);
            var cached = await SystemInfoService.GetSnapshotAsync(forceRefresh: false);
            if (string.IsNullOrWhiteSpace(fresh.Cpu) || fresh.Cpu.Contains("neuvedeno", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("CPU identity is missing.");
            if (string.IsNullOrWhiteSpace(fresh.Motherboard) || fresh.Motherboard.Contains("neuvedena", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Motherboard identity is missing.");
            if (string.IsNullOrWhiteSpace(fresh.RamHardware) || !fresh.RamHardware.Contains("GB", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("RAM hardware identity is missing.");
            if (!string.Equals(fresh.Cpu, cached.Cpu, StringComparison.Ordinal) ||
                !string.Equals(fresh.Motherboard, cached.Motherboard, StringComparison.Ordinal) ||
                !string.Equals(fresh.RamHardware, cached.RamHardware, StringComparison.Ordinal))
                throw new InvalidOperationException("Hardware identity cache mismatch.");
        });
    }

    private static async Task RunServiceRecommendedFastReadSmokeGateAsync()
    {
        await RunSmokeGateAsync("SERVICE_RECOMMENDED_FAST_READ_SMOKE",
            ServiceCatalogService.RunRecommendedStartModesSmokeAsync);
    }

    private static async Task RunStorageProbeSmokeGateAsync()
    {
        await RunSmokeGateAsync("STORAGE_PROBE_SMOKE", async () =>
        {
            var disks = await Task.Run(NativeSystemProbeService.ReadStorage);
            if (disks.Count == 0 || disks.Any(x => string.IsNullOrWhiteSpace(x.Name)))
                throw new InvalidOperationException("Storage probe returned invalid disk inventory.");
            if (disks.All(x => string.IsNullOrWhiteSpace(x.DriverProvider) || string.IsNullOrWhiteSpace(x.DriverVersion)))
                throw new InvalidOperationException("Storage probe returned no verified disk driver metadata.");
            NativeSystemProbeService.InvalidateStorageCache(preserveStableDriverMetadata: true);
            var refreshed = await Task.Run(NativeSystemProbeService.ReadStorage);
            if (refreshed.Count != disks.Count)
                throw new InvalidOperationException("Storage refresh changed disk count unexpectedly.");
        });
    }

    private static async Task RunStorageTemperatureStaleCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("STORAGE_TEMPERATURE_STALE_CACHE_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
            await NativeSystemProbeService.RunStorageTemperatureStaleCacheSmokeAsync(cts.Token);
        });
    }

    private static async Task RunWriteAheadTransactionSmokeGateAsync()
    {
        await RunSmokeGateAsync("WRITE_AHEAD_TRANSACTION_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            await WriteAheadTransactionService.RunPersistenceSmokeAsync(cts.Token);
        });
    }

    private static async Task RunWorkerIpcOutputPathSmokeGateAsync()
    {
        await RunSmokeGateAsync("WORKER_IPC_OUTPUT_PATH_SMOKE", () =>
        {
            LogService.Info("regression", WorkerIpcSecurity.RunOutputPathSmoke());
            return Task.CompletedTask;
        });
    }

    private static async Task RunWorkerIpcCleanupSmokeGateAsync()
    {
        await RunSmokeGateAsync("WORKER_IPC_CLEANUP_SMOKE", () =>
        {
            WorkerClientService.RunIpcCleanupSmoke();
            return Task.CompletedTask;
        });
    }

    private static async Task RunUpdateRetentionSmokeGateAsync()
    {
        await RunSmokeGateAsync("UPDATE_RETENTION_SMOKE", () =>
        {
            AppUpdateService.RunRetentionSmoke();
            return Task.CompletedTask;
        });
    }

    private static async Task RunStartupInventorySmokeGateAsync()
    {
        await RunSmokeGateAsync("STARTUP_INVENTORY_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
            StartupManagerService.InvalidateCache();
            int before = StartupManagerService.LoadCountForDiagnostics;
            var first = StartupManagerService.GetAsync(forceRefresh: true, forceTaskSchedulerRefresh: true);
            var second = StartupManagerService.GetAsync(forceRefresh: true, forceTaskSchedulerRefresh: true);
            var pair = await Task.WhenAll(first, second).WaitAsync(cts.Token);
            int loads = StartupManagerService.LoadCountForDiagnostics - before;
            if (loads != 1)
                throw new InvalidOperationException($"Startup inventory single-flight failed: loads={loads}.");
            var items = pair[0];
            if (items.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
                throw new InvalidOperationException("Startup inventory contains duplicate IDs.");
        });
    }

    private static async Task RunTweakDriftWatchdogSmokeGateAsync()
    {
        await RunSmokeGateAsync("TWEAK_DRIFT_WATCHDOG_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(90));
            _ = await TweakDriftWatchdogService.CheckAppliedTweaksAsync(cts.Token);
        });
    }

    private static async Task RunWindowsBuildRevalidationSmokeGateAsync()
    {
        await RunSmokeGateAsync("WINDOWS_BUILD_REVALIDATION_SMOKE", () =>
        {
            var state = WindowsBuildRevalidationService.CheckAndUpdate();
            int current = Environment.OSVersion.Version.Build;
            if (state.CurrentBuild != current)
                throw new InvalidOperationException($"Windows build revalidation mismatch: state={state.CurrentBuild} current={current}.");
            return Task.CompletedTask;
        });
    }

    private static async Task RunNicCapabilitySmokeGateAsync()
    {
        await RunSmokeGateAsync("NIC_CAPABILITY_SMOKE", async () =>
        {
            NativeNicTuningService.ValidateProviderReadStateClassificationForSmoke();
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            var caps = await PerformanceProfilesService.GetNicCapabilitiesAsync(cts.Token);
            string adapter = caps.TryGetValue("Adapter", out var adapterName) ? adapterName : string.Empty;
            if (string.IsNullOrWhiteSpace(adapter))
                throw new InvalidOperationException("NIC capability smoke did not find an active adapter.");
            foreach (string key in new[] { "Interrupt Moderation", "Flow Control", "Packet Coalescing", "RSS", "RSC", "Selective Suspend" })
                if (!caps.ContainsKey(key))
                    throw new InvalidOperationException("NIC capability smoke missing: " + key);
        });
    }

    private static async Task RunNetworkTransitionSingleflightSmokeGateAsync()
    {
        await RunSmokeGateAsync("NETWORK_TRANSITION_SINGLEFLIGHT_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            await NetworkTransitionStateService.RunSingleFlightSmokeAsync(cts.Token);
        });
    }

    private static async Task RunAiCloudUploadDedupSmokeGateAsync()
    {
        await RunSmokeGateAsync("AI_CLOUD_UPLOAD_DEDUP_SMOKE", () =>
        {
            DateTime nowUtc = DateTime.UtcNow;
            if (!AiCloudProfileService.CanReuseRecentUpload("payload", "payload", "authA", "authA",
                    nowUtc.AddMinutes(-1), nowUtc))
                throw new InvalidOperationException("Recent matching cloud upload should be reusable.");
            if (AiCloudProfileService.CanReuseRecentUpload("payload", "payload", "authA", "authB",
                    nowUtc.AddMinutes(-1), nowUtc))
                throw new InvalidOperationException("Cloud upload cache reused a different OAuth session.");
            if (AiCloudProfileService.CanReuseRecentUpload("payload", "changed", "authA", "authA",
                    nowUtc.AddMinutes(-1), nowUtc))
                throw new InvalidOperationException("Cloud upload cache reused changed content.");
            if (AiCloudProfileService.CanReuseRecentUpload("payload", "payload", "authA", "authA",
                    nowUtc.AddMinutes(-4), nowUtc))
                throw new InvalidOperationException("Cloud upload cache should expire.");
            if (AiCloudProfileService.CanReuseRecentUpload("payload", "payload", "authA", "authA",
                    nowUtc.AddMinutes(1), nowUtc))
                throw new InvalidOperationException("Future-dated cloud upload cache should not be reusable.");
            return Task.CompletedTask;
        });
    }

    private static async Task RunUserScopedCacheClockSkewSmokeGateAsync()
    {
        await RunSmokeGateAsync("USER_SCOPED_CACHE_CLOCK_SKEW_SMOKE", () =>
        {
            string key = "release-cache-clock-skew-" + Guid.NewGuid().ToString("N");
            try
            {
                UserScopedCacheService.Write(key, "healthy");
                if (!UserScopedCacheService.TryRead<string>(key, TimeSpan.FromMinutes(10), out var initial) ||
                    initial != "healthy")
                    throw new InvalidOperationException("User-scoped cache initial write/read mismatch.");

                UserScopedCacheService.BackdateForSmoke(key, TimeSpan.FromMinutes(-5));
                if (UserScopedCacheService.TryRead<string>(key, TimeSpan.FromMinutes(10), out _))
                    throw new InvalidOperationException("Future-dated user cache should not be accepted.");

                UserScopedCacheService.BackdateForSmoke(key, TimeSpan.FromMinutes(11));
                if (UserScopedCacheService.TryRead<string>(key, TimeSpan.FromMinutes(10), out _))
                    throw new InvalidOperationException("Expired user cache should not be accepted.");
            }
            finally
            {
                UserScopedCacheService.Remove(key);
            }
            return Task.CompletedTask;
        });
    }

    private static async Task RunMemoryCompressionCacheSmokeGateAsync()
    {
        await RunSmokeGateAsync("MEMORY_COMPRESSION_CACHE_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
            await WindowsActions.RunMemoryCompressionCacheSmokeAsync(cts.Token);
        });
    }
}

