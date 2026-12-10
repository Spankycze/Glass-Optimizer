using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunFullSmokeAsync(string[] cli, long windowActivatedMs, MainWindow fullMw)
    {
            try
            {
                int navigationFailuresAtStart = fullMw.NavigationFailureCount;
                if (navigationFailuresAtStart != 0)
                    throw new InvalidOperationException($"Full smoke started with {navigationFailuresAtStart} navigation failure(s).");
                if (windowActivatedMs > 1500) throw new InvalidOperationException($"Startup audit failed: Window.Activated at {windowActivatedMs} ms.");
                LogService.Info("regression", fullMw.RunChangelogPagingPolicySmoke());
                LogService.Info("regression", TweakBatchHistoryService.RunPartialRestoreHistorySmoke());
                LogService.Info("regression", await LogTailService.RunTailBoundarySmokeAsync());
                LogService.Info("regression", WallpaperThemeService.RunWallpaperRollbackSmoke());
                LogService.Info("regression", UserFeatureProfileService.RunFeatureProfileFailClosedSmoke());
                LogService.Info("regression", FanProfileService.RunFanHeartbeatInputSmoke());
                LogService.Info("regression", SafePresetProfileService.RunFailClosedPresetSmoke());
                LogService.Info("regression", UpstreamSourceUpdateService.RunInterruptedSnapshotRecoverySmoke());
                LogService.Info("regression", await AiCloudProfileService.RunCloudAuthEpochSmokeAsync());
                LogService.Info("regression", TweakDriftWatchdogService.RunDriftIncompleteSmoke());
                LogService.Info("regression", GoogleDriveOAuthService.RunSignOutPersistenceSafetySmoke());
                LogService.Info("regression", UserFeatureProfileService.RunMigrationSafetySmoke());
                LogService.Info("regression", SelfHealingJsonService.RunQuarantinePreservationSmoke());
                LogService.Info("regression", await NativeSystemProbeService.RunStorageTemperatureGenerationSmokeAsync());
                LogService.Info("regression", CursorCommunityPackService.RunCommunityCursorAtomicSmoke());
                LogService.Info("regression", await ProcessRunner.RunProcessQueueDeadlineSmokeAsync());
                LogService.Info("regression", await OperationCoordinator.RunQueueDeadlineSmokeAsync());
                LogService.Info("regression", GpuDriverService.RunResumeIntegritySmoke());
                LogService.Info("regression", ArchiveSafetyService.RunArchiveEntrySmoke());
                LogService.Info("regression", ArchiveSafetyService.RunExtractedTreeSmoke());
                LogService.Info("regression", FileSecurityService.RunTrustedSignerIdentitySmoke());
                LogService.Info("regression", SpankyExtensionService.RunManifestValidationSmoke());
                LogService.Info("regression", await AtomicFileService.RunAtomicReplacementSmokeAsync());
                LogService.Info("regression", HardwareTelemetryBridgeService.RunBridgeRecoveryTaskSmoke());
                LogService.Info("regression", HardwareTelemetryBridgeService.RunBridgeSnapshotAtomicRetrySmoke());
                LogService.Info("regression", GpuNvapiUsageService.RunInteropPolicySmoke());
                LogService.Info("regression", DiskPdhUsageService.RunRetryPolicySmoke());
                LogService.Info("regression", BufferbloatDiagnosticService.RunPolicySmoke());
                LogService.Info("regression", SelectedFixerChecksService.RunPolicySmoke());
                LogService.Info("regression", FirmwareMemoryReadinessService.RunPolicySmoke());
                LogService.Info("regression", GameReadyCompatibilityService.RunPolicySmoke());
                LogService.Info("regression", WindowsDefaultGuardService.RunPolicySmoke());
                LogService.Info("regression", WindowsDefaultGuardService.RunJournalContentionSmoke());
                LogService.Info("regression", BluetoothAdapterHealthService.RunPolicySmoke());
                LogService.Info($"STARTUP_AUDIT_OK activatedMs={windowActivatedMs}");
                await Task.Delay(350);
                LogService.Info("FULL_SMOKE_STARTUP_OK");
                await WatchdogService.RunAsync("watchdog-complete-smoke", async ct => await Task.Delay(5, ct), TimeSpan.FromSeconds(1));
                bool watchdogTimedOut = false;
                try
                {
                    await WatchdogService.RunAsync("watchdog-timeout-smoke", async ct => await Task.Delay(200, ct), TimeSpan.FromMilliseconds(20), logTimeoutAsError: false);
                }
                catch (TimeoutException) { watchdogTimedOut = true; }
                if (!watchdogTimedOut) throw new InvalidOperationException("Watchdog timeout smoke did not time out.");
                using (var watchdogCancel = new System.Threading.CancellationTokenSource())
                {
                    watchdogCancel.CancelAfter(20);
                    bool externalCancelled = false;
                    try
                    {
                        await WatchdogService.RunAsync("watchdog-cancel-smoke", async ct => await Task.Delay(200, ct), TimeSpan.FromSeconds(1), watchdogCancel.Token);
                    }
                    catch (OperationCanceledException) { externalCancelled = true; }
                    if (!externalCancelled) throw new InvalidOperationException("Watchdog external cancellation smoke did not cancel.");
                }
                LogService.Info("WATCHDOG_SMOKE_OK");
                var fullPhase = System.Diagnostics.Stopwatch.StartNew();
                long fullPhaseLast = 0;
                void FullPhase(string name)
                {
                    long now = fullPhase.ElapsedMilliseconds;
                    LogService.Info("full-smoke", $"FULL_SMOKE_PHASE {name}={now - fullPhaseLast}ms total={now}ms");
                    fullPhaseLast = now;
                }
                await ProcessRunner.RunHardeningSmokeAsync();
                LogService.Info("PROCESS_HARDENING_SMOKE_OK");
                // Real isolated atomic file I/O; no real motion.txt preference changes.
                LogService.Info("regression", UiMotionSettingsService.RunIsolatedPersistenceSmoke());
                FullPhase("process-hardening");
                await fullMw.RunDirtyRefreshCoalescingSmokeAsync();
                await fullMw.RunSectionSmokeTestAsync();
                await fullMw.RunDeferredWindowSetupSmokeAsync();
                await fullMw.RunDeferredTitlebarSmokeAsync();
                await fullMw.RunSidebarDeferredSmokeAsync();
                await fullMw.RunHeroActionDeferredSmokeAsync();
                await fullMw.RunUserNavigationNoOpSmokeAsync();
                await fullMw.RunSystemDeferredRenderSmokeAsync();
                await fullMw.RunPrivacyDeferredRenderSmokeAsync();
                await fullMw.RunPrivacyRevisionRefreshSmokeAsync();
                await fullMw.RunUiDeferredRenderSmokeAsync();
                await fullMw.RunToggleStateConsistencySmokeAsync();
                await fullMw.RunImmediateToggleBackendSmokeAsync();
                await fullMw.RunContextMenuUiSmokeAsync();
                await fullMw.RunUpdateVirtualCacheSmokeAsync();
                await fullMw.RunNetworkDeferredRenderSmokeAsync();
                LogService.Info(MainWindow.RunDnsApplyPlanSmoke());
                LogService.Info(DnsProfileService.RunReadbackGuardSmoke());
                LogService.Info(StartupManagerService.RunDeltaSmoke());
                LogService.Info(StartupManagerService.RunRegistryMoveCollisionSmoke());
                await fullMw.RunMtuReadbackSmokeAsync();
                await fullMw.RunMtuProbeSmokeAsync();
                await fullMw.RunSpicetifyDeferredRenderSmokeAsync();
                await fullMw.RunRestoreCacheSmokeAsync();
                await fullMw.RunPageCacheLifetimeSmokeAsync();
                await fullMw.RunOptimizationPlanSmokeAsync();
                FullPhase("navigation-render-cache-smokes");
                // Section smoke immediately above already completed one full catalog pass.
                // Keep standalone regression at 3 passes; Full Smoke adds two more for 3 total passes.
                await fullMw.RunRegressionSmokeTestAsync(repeatedNavigationPasses: 2);
                LogService.Info("regression", "AI_PROGRESS_UI_SMOKE_OK");
                await fullMw.RunPerformanceSmokeAsync();
                FullPhase("regression-performance");
                fullMw.RunBackingCacheTrimSmoke();
                fullMw.RunIdleCacheTrimSmoke();
                FullPhase("cache-trim");
                await fullMw.RunLeakAndCancellationAuditAsync();
                FullPhase("leak-cancellation");
                await fullMw.RunSoakAuditAsync();
                FullPhase("soak-audit");
                var batchErrors = await WorkerClientService.RunAsync<string[]>("service-set-batch",
                    WorkerPayloads.Encode(new ServiceBatchRequest(Array.Empty<ServiceChangeRequest>())), TimeSpan.FromSeconds(20));
                if (batchErrors.Length != 0) throw new InvalidOperationException("Empty service batch returned errors.");
                LogService.Info("SERVICE_BATCH_WORKER_SMOKE_OK");
                var taskBatchErrors = await new TaskSchedulerService().SetEnabledBatchAsync(Array.Empty<(string Path, bool Enabled)>());
                if (taskBatchErrors.Length != 0) throw new InvalidOperationException("Empty task batch returned errors.");
                LogService.Info("TASK_BATCH_COM_SMOKE_OK");
                TaskSchedulerService.RunCacheMergeSmoke();
                await TaskSchedulerService.RunBasicCachePreservationSmokeAsync();
                PowerPlanGuardService.RunArgumentSmoke();
                var mutationAudit = await NonTweakMutationAuditService.RunAsync();
                LogService.Info($"NON_TWEAK_MUTATION_AUDIT audited={mutationAudit.Audited} failed={mutationAudit.Failed} {string.Join("; ", mutationAudit.Details)}");
                if (mutationAudit.Failed > 0) throw new InvalidOperationException("Non-tweak mutation audit failed: " + string.Join(" | ", mutationAudit.Details.Where(x => x.Contains("=FAIL", StringComparison.OrdinalIgnoreCase))));
                var stateAudit = await StateAccuracyAuditService.RunAsync();
                LogService.Info($"STATE_ACCURACY_AUDIT audited={stateAudit.Audited} unsupported={stateAudit.Unsupported} failed={stateAudit.Failed}");
                if (stateAudit.Failed > 0) throw new InvalidOperationException("State accuracy audit failed: " + string.Join(" | ", stateAudit.Issues.Take(8)));
                var compat = PlatformCompatibilityAuditService.Run();
                LogService.Info("COMPAT_AUDIT " + compat.Summary);
                if (!compat.FutureBuildSafe) throw new InvalidOperationException("Platform compatibility audit failed: " + compat.Summary);
                if (!compat.StandardCimv2 || !compat.MmAgent) LogService.Info("COMPAT_DEGRADED providers missing; affected features stay Unsupported instead of failing navigation.");
                FullPhase("worker-state-compat-audits");
                int navigationFailuresAtEnd = fullMw.NavigationFailureCount;
                if (navigationFailuresAtEnd != navigationFailuresAtStart)
                    throw new InvalidOperationException(
                        $"Full smoke observed hidden navigation failures: start={navigationFailuresAtStart} end={navigationFailuresAtEnd}.");
                LogService.Info("FULL_SMOKE_NAVIGATION_FAILURE_GUARD_OK count=0");
                LogService.Info("FULL_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("FULL_SMOKE_FAIL", ex); Environment.Exit(51); }
            return true;
    }

    private async Task<bool> RunStartupSmokeAsync(string[] cli, long windowActivatedMs)
    {
            await Task.Delay(2500);
            LogService.Info($"STARTUP_SMOKE_OK activatedMs={windowActivatedMs}");
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunPowerPreviewAsync(string[] cli, long windowActivatedMs, MainWindow powerPreviewMw)
    {
            await Task.Delay(350);
            await powerPreviewMw.ShowPowerPreviewAsync();
            return true;
    }

    private async Task<bool> RunPowerUiSmokeAsync2(string[] cli, long windowActivatedMs, MainWindow powerMw)
    {
            await Task.Delay(250);
            await powerMw.RunPowerUiSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunNicUiSmokeAsync(string[] cli, long windowActivatedMs, MainWindow nicMw)
    {
            await Task.Delay(500);
            await nicMw.RunNicUiSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunMtuSmokeAsync(string[] cli, long windowActivatedMs, MainWindow mtuMw)
    {
            await Task.Delay(250);
            await mtuMw.RunMtuReadbackSmokeAsync();
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunMtuProbeSmokeAsync(string[] cli, long windowActivatedMs, MainWindow mtuProbeMw)
    {
            await Task.Delay(250);
            await mtuProbeMw.RunMtuProbeSmokeAsync();
            Environment.Exit(0);
            return true;
    }
}

