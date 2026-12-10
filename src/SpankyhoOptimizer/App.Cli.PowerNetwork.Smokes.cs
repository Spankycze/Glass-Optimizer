using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunBadTweakRepairSmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(2));
                await SystemRepairDiagnosticsService.RepairBadTweaksAsync(cts.Token);
                var report = await SystemRepairDiagnosticsService.ScanAsync(cts.Token);
                var bad = report.FirstOrDefault(x => x.Area == "Škodlivé / legacy tweaky");
                if (bad == null || !bad.Healthy)
                    throw new InvalidOperationException("Bad tweak repair read-back failed: " + bad?.Detail);
                LogService.Info("BAD_TWEAK_REPAIR_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("BAD_TWEAK_REPAIR_SMOKE_FAIL", ex); Environment.Exit(72); }
            return true;
    }

    private bool RunUpdateRetentionSmoke(string[] cli)
    {
            try
            {
                AppUpdateService.RunRetentionSmoke();
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("UPDATE_RETENTION_SMOKE_FAIL", ex); Environment.Exit(71); }
            return true;
    }

    private async Task<bool> RunStartupInventorySmokeAsync(string[] cli)
    {
            try
            {
                await RunStartupInventoryPhaseAsync();
            }
            catch (Exception ex) { LogService.Error("STARTUP_INVENTORY_SMOKE_FAIL", ex); Environment.Exit(70); }
            return true;
    }

    private async Task<bool> RunDriftWatchdogSmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(90));
                var report = await TweakDriftWatchdogService.CheckAppliedTweaksAsync(cts.Token);
                LogService.Info(AdaptivePowerEppTuner.RunOfflineSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunAdaptiveStatusHotpathSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunAdaptiveSharedTickSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunEppSameTickReuseSmoke());
                LogService.Info(AiSmartRuntimeService.RunWorkloadDictionaryReuseSmoke());
                LogService.Info(HardwareTelemetryBridgeService.RunBridgeIdentityReuseSmoke());
                LogService.Info(HardwareTelemetryBridgeService.RunBridgeRecoveryTaskSmoke());
                LogService.Info(AiSmartRuntimeService.RunAverageRpmNoAllocationSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunEppStatusReadPolicySmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunAdaptiveRampTargetsSmoke());
                LogService.Info(FanProfileService.RunFanCurveAllocationSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunProcessNameReuseSmoke());
                LogService.Info(AiSelfOptimizationService.RunSameProcessHealthReuseSmoke());
                LogService.Info(AiSelfOptimizationService.RunHealthFingerprintValueSmoke());
                LogService.Info(AdaptivePowerRuntimeService.RunAutonomousEppControlSmoke());
                LogService.Info(ForegroundProcessProbe.RunSnapshotReuseSmoke());
                LogService.Info(await TweakBatchHistoryService.RunOverviewSnapshotCacheSmokeAsync(cts.Token));
                LogService.Info(AiSystemSmoothnessGuardService.RunOfflineSmoke());
                LogService.Info(AiStorageGuardianService.RunOfflineSmoke());
                LogService.Info(StorageOptimizationService.RunTrimParserSmoke());
                LogService.Info(StorageOptimizationService.RunSnapshotMonotonicCacheSmoke());
                LogService.Info($"TWEAK_DRIFT_WATCHDOG_SMOKE_OK checked={report.Checked} drifted={report.Drifted.Length}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("TWEAK_DRIFT_WATCHDOG_SMOKE_FAIL", ex); Environment.Exit(71); }
            return true;
    }

    private async Task<bool> RunPowerProfileSmokeAsync(string[] cli)
    {
            await RunBackendSmokeAsync("POWER_PROFILE", 31, PerformanceProfilesService.ApplyPerformancePowerProfileAsync);
            return true;
    }

    private async Task<bool> RunPowerRegistryPrewarmSmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(20));
                PowerPlanStateService.InvalidateCache();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                bool warmed = await PowerPlanStateService.TryPrewarmRegistrySnapshotAsync(cts.Token);
                long warmMs = sw.ElapsedMilliseconds;
                if (!warmed || PowerPlanStateService.TryGetFreshSnapshot() == null)
                    throw new InvalidOperationException("Power registry prewarm did not publish a snapshot.");
                sw.Restart();
                var cached = await PowerPlanStateService.ReadAsync(cts.Token);
                long readMs = sw.ElapsedMilliseconds;
                if (cached.Settings.Count == 0)
                    throw new InvalidOperationException("Power registry prewarm returned an empty settings snapshot.");
                LogService.Info($"POWER_REGISTRY_PREWARM_SMOKE_OK warmMs={warmMs} cachedReadMs={readMs} settings={cached.Settings.Count}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWER_REGISTRY_PREWARM_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private async Task<bool> RunPowerPlanGuardSmokeAsync(string[] cli)
    {
            return await RunPowerPlanGuardSmokeAsyncPhase(cli);
    }

    private async Task<bool> RunRealtekSummarySmokeAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(10));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string summary = await WindowsActions.GetRealtekSummaryAsync(cts.Token);
                sw.Stop();
                if (string.IsNullOrWhiteSpace(summary))
                    throw new InvalidOperationException("Realtek summary je prázdné.");
                LogService.Info("network", $"REALTEK_SUMMARY_SMOKE_OK elapsedMs={sw.ElapsedMilliseconds} chars={summary.Length}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("network", "REALTEK_SUMMARY_SMOKE_FAIL", ex);
                Environment.Exit(88);
            }
            return true;
    }
}

