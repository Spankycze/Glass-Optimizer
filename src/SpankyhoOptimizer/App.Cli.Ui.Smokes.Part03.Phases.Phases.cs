using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<Action<string>> RunFullSmokePhaseBAsyncPhase(string[] cli, MainWindow fullMw)
    {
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
            LogService.Info(await DnsProfileService.RunReadbackGuardSmokeAsync());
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
        return FullPhase;
    }
}

