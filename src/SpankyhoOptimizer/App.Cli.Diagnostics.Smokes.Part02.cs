using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private bool RunProviderDegradationSmoke(string[] cli)
    {
            var mem = CatalogService.GetTweaks("memory").First(x => x.Id.Equals("mem.compression", StringComparison.OrdinalIgnoreCase));
            var caps = new WindowsCapabilitySnapshot(Environment.OSVersion.Version.Build, "smoke", true, false, true, true, true, new[] { "PS_MMAgent" });
            var check = TweakCompatibilityService.CheckStatic(mem, caps);
            if (check.Supported)
            {
                LogService.Error("PROVIDER_DEGRADATION_SMOKE_FAIL");
                Environment.Exit(54);
                return true;
            }
            LogService.Info("PROVIDER_DEGRADATION_SMOKE_OK reason=" + check.Reason);
            Environment.Exit(0);
            return true;
    }

    private bool RunGpuPersistentFlightSmoke(string[] cli)
    {
            try
            {
                LogService.Info(GpuDriverService.RunGpuPersistentWarmFlightPolicySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("GPU_PERSISTENT_FLIGHT_POLICY_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
    }

    private async Task<bool> RunGpuDetectionSmokeAsync(string[] cli)
    {
            try
            {
                var coldSw = System.Diagnostics.Stopwatch.StartNew();
                var cold = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                if (cold == null) throw new InvalidOperationException("GPU not detected on cold refresh.");
                long coldMs = coldSw.ElapsedMilliseconds;

                var warmSw = System.Diagnostics.Stopwatch.StartNew();
                var warm = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                if (warm == null) throw new InvalidOperationException("GPU not detected on warm refresh.");
                long warmMs = warmSw.ElapsedMilliseconds;

                // Read-only driver-cache invalidation regression: a PnP event
                // must discard BOTH memory and persisted state; a subsequent
                // fresh scan should recreate exactly one current snapshot.
                long oldGeneration = GpuDriverService.DetectionCacheGeneration;
                GpuDriverService.InvalidateDetectionCache();
                if (GpuDriverService.DetectionCacheGeneration != oldGeneration + 1)
                    throw new InvalidOperationException("GPU PnP invalidation generation did not change.");
                var postPnP = await GpuDriverService.TryWarmPersistentDetectionCacheAsync();
                if (postPnP != null)
                    throw new InvalidOperationException("GPU invalidation reused stale persisted GPU information.");
                var refreshed = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                var cached = await GpuDriverService.DetectPrimaryGpuAsync();
                if (refreshed == null || !ReferenceEquals(refreshed, cached))
                    throw new InvalidOperationException("GPU fresh scan was not published as the active cache.");

                LogService.Info($"GPU_DETECTION_SMOKE_OK coldMs={coldMs} warmMs={warmMs} gpu={warm.Name} version={warm.DisplayVersion} pnpGenerationChanged=true staleDiskRejected=true");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("GPU_DETECTION_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
    }

    private async Task<bool> RunGpuDriverSmokeAsync(string[] cli)
    {
            try
            {
                var gpu = await GpuDriverService.DetectPrimaryGpuAsync();
                if (gpu == null) throw new InvalidOperationException("GPU not detected");
                var official = await GpuDriverService.CheckOfficialAsync(gpu);
                var ex = await GpuDriverService.CheckExostenzaAsync();
                if (ex != null) ex = await GpuDriverService.ResolveExostenzaDownloadAsync(ex);
                LogService.Info("GPU_DRIVER_SMOKE_OK | " + gpu.Name + " | installed=" + gpu.DisplayVersion +
                    " | official=" + (official?.Version ?? "n/a") + " | exostenza=" + (ex?.Version ?? "n/a") +
                    " | direct=" + (string.IsNullOrWhiteSpace(ex?.DownloadUrl) ? "no" : "yes"));
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GPU_DRIVER_SMOKE_FAIL", ex); Environment.Exit(41); }
            return true;
    }

    private async Task<bool> RunSingleInstanceSmokeAsync(string[] cli)
    {
            try
            {
                LogService.Info(RunSingleInstanceMutexSmoke());
                LogService.Info(await RunSingleInstanceHandoffWatcherSmokeAsync());
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SINGLE_INSTANCE_SMOKE_FAIL", ex); Environment.Exit(41); }
            return true;
    }

    private async Task<bool> RunAiCloudAuthEpochSmokeAsync(string[] cli)
    {
            try
            {
                LogService.Info("regression", await AiCloudProfileService.RunCloudAuthEpochSmokeAsync());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "AI_CLOUD_AUTH_EPOCH_SMOKE_FAIL", ex);
                Environment.Exit(128);
            }
            return true;
    }

    private bool RunTweakDriftIncompleteSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", TweakDriftWatchdogService.RunDriftIncompleteSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "TWEAK_DRIFT_INCOMPLETE_SMOKE_FAIL", ex);
                Environment.Exit(127);
            }
            return true;
    }

    private bool RunGoogleSignoutPersistenceSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", GoogleDriveOAuthService.RunSignOutPersistenceSafetySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "GOOGLE_SIGNOUT_PERSISTENCE_SMOKE_FAIL", ex);
                Environment.Exit(125);
            }
            return true;
    }

    private bool RunDataRootCleanupSafetySmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", DataRootCleanupService.RunRecognitionSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "DATA_ROOT_CLEANUP_SAFETY_SMOKE_FAIL", ex);
                Environment.Exit(124);
            }
            return true;
    }

    private bool RunTweakPartialRestoreHistorySmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", TweakBatchHistoryService.RunPartialRestoreHistorySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "TWEAK_PARTIAL_RESTORE_HISTORY_SMOKE_FAIL", ex);
                Environment.Exit(123);
            }
            return true;
    }

    private async Task<bool> RunLogTailBoundarySmokeAsync(string[] cli)
    {
            try
            {
                LogService.Info("regression", await LogTailService.RunTailBoundarySmokeAsync());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "LOG_TAIL_BOUNDARY_SMOKE_FAIL", ex);
                Environment.Exit(122);
            }
            return true;
    }

    private bool RunWallpaperTransactionSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", WallpaperThemeService.RunWallpaperRollbackSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "WALLPAPER_TRANSACTION_SMOKE_FAIL", ex);
                Environment.Exit(121);
            }
            return true;
    }

    private bool RunUserFeatureFailClosedSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", UserFeatureProfileService.RunFeatureProfileFailClosedSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "USER_FEATURE_FAIL_CLOSED_SMOKE_FAIL", ex);
                Environment.Exit(120);
            }
            return true;
    }

    private bool RunSafePresetFailClosedSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", SafePresetProfileService.RunFailClosedPresetSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "SAFE_PRESET_FAIL_CLOSED_SMOKE_FAIL", ex);
                Environment.Exit(119);
            }
            return true;
    }

    private bool RunUpstreamSnapshotRecoverySmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", UpstreamSourceUpdateService.RunInterruptedSnapshotRecoverySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "UPSTREAM_SNAPSHOT_RECOVERY_SMOKE_FAIL", ex);
                Environment.Exit(117);
            }
            return true;
    }
}

