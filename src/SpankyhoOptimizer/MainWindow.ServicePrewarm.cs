using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private bool _virtualControlFactoriesPrewarmed;
    private bool _virtualTweakResourcesPrewarmed;
    private bool _powerCardFactoryPrewarmed;
    private bool _actionButtonFactoriesPrewarmed;
    private bool _driverUiFactoryPrewarmed;
    private Microsoft.UI.Xaml.FrameworkElement? _prewarmedDebloatLoadingHero;
    private AppThemePreference? _prewarmedDebloatThemePreference;

    private async Task PrewarmVirtualTweakPipelineAsync()
    {
        // Start the tiny persisted Components profile hydrate on a worker immediately after
        // first render so first Components navigation only hits the in-memory cache.
        var profileWarmTask = Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _ = UserFeatureProfileService.Load();
            LogService.Info("performance", $"COMPONENT_PROFILE_PREWARM ms={sw.ElapsedMilliseconds}");
        });

        // Keep the latency-critical virtual tweak path together. Power/common controls have
        // their own delayed stages and must not extend this startup scope by ~1 second.
        await PrewarmVirtualTweakResourcesEarlyAsync().ConfigureAwait(false);
        if (!CanCommitOverviewPrewarm(_virtualTweakResourcesPrewarmed,
                _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        await PrewarmActionButtonFactoriesEarlyAsync().ConfigureAwait(false);
        // An aborted/rejected action-button stage may leave Overview active;
        // do not queue more expensive UI factory work unless BOTH prerequisite
        // prewarm sets really finished. Preserve their on-demand fallbacks.
        if (!CanContinueOverviewPrewarm(_virtualTweakResourcesPrewarmed,
                _actionButtonFactoriesPrewarmed, _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        await PrewarmVirtualControlFactoriesAfterFirstRenderAsync().ConfigureAwait(false);
        if (!CanCommitOverviewPrewarm(_virtualControlFactoriesPrewarmed,
                _section == "overview"))
        {
            await profileWarmTask.ConfigureAwait(false);
            return;
        }
        // Driver row/shell factories are optional and unrelated to System
        // navigation. Do not charge their 9+6+4ms UI work to the awaited
        // virtual-tweak pipeline: strict first-System navigation follows it.
        // Let them warm later only if the user remains on Overview.
        SafeTaskService.Forget(
            PrewarmDriverUiFactoryAfterFirstRenderAsync(),
            "prewarm", "Optional driver UI factory warmup");
        await profileWarmTask.ConfigureAwait(false);
    }

    private async Task PrewarmVirtualTweakResourcesEarlyAsync()
    {
        // Keep the prewarm close to first render, but split cold XAML/resource activation across
        // Low-priority dispatcher turns so one 15-25 ms callback cannot cause a visible post-startup hitch.
        await Task.Yield();
        if (_section != "overview") return;

        var total = System.Diagnostics.Stopwatch.StartNew();

        if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("tweak-template", () =>
            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate")).ConfigureAwait(false)) return;
        if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("task-template", () =>
            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TaskRowTemplateV136")).ConfigureAwait(false)) return;
        if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("startup-template", () =>
            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("StartupRowTemplateV209")).ConfigureAwait(false)) return;
        if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("items-panel", () =>
            _ = UiResourceService.Get<Microsoft.UI.Xaml.Controls.ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")).ConfigureAwait(false)) return;
        if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("icons", () =>
        {
            _ = SectionIconSource("system");
            _ = SectionIconSource("privacy");
            _ = SectionIconSource("ui");
            _ = SectionIconSource("update");
            _ = SectionIconSource("gpu");
            _ = SectionIconSource("drivers");
        }).ConfigureAwait(false)) return;

        // Navigation can switch pages between the final await and commit.
        if (!CanCommitOverviewPrewarm(true, _section == "overview")) return;
        _virtualTweakResourcesPrewarmed = true;
        LogService.Info("performance", $"VIRTUAL_RESOURCE_EARLY_PREWARM staged=true totalWallMs={total.ElapsedMilliseconds}");
    }

    // The dispatcher may accept a stage after navigation has left Overview.
    // A skipped/rejected stage is NOT a completed prewarm. Callers must
    // preserve the on-demand System fallback rather than setting ready=true.
    private static bool CanCommitOverviewPrewarm(bool stageRan, bool stillOnOverview) =>
        stageRan && stillOnOverview;

    // Two independent prerequisites must be ready before optional virtual
    // factory construction can consume further UI dispatcher turns.
    private static bool CanContinueOverviewPrewarm(
        bool resourcesReady, bool actionsReady, bool stillOnOverview) =>
        resourcesReady && actionsReady && stillOnOverview;

    private Task<bool> RunLowPriorityVirtualResourcePrewarmStageAsync(string stage, System.Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool ran = _section == "overview";
                if (ran) action();
                tcs.TrySetResult(ran);
            }
            catch (System.Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);

        return tcs.Task;
    }

    private async Task PrewarmActionButtonFactoriesEarlyAsync()
    {
        if (_actionButtonFactoriesPrewarmed) return;

        if (!await RunNormalPriorityFactoryPrewarmStageAsync("quick-action", () =>
            _ = QuickButton("Prewarm", () => Task.CompletedTask)).ConfigureAwait(false)) return;

        await Task.Yield();

        if (!await RunNormalPriorityFactoryPrewarmStageAsync("primary-action", () =>
            _ = PrimaryQuickButton("Prewarm", () => Task.CompletedTask)).ConfigureAwait(false)) return;

        // Give the dispatcher another scheduling boundary before selector-specific work.
        await Task.Yield();

        if (!await RunNormalPriorityFactoryPrewarmStageAsync("components-selector", () =>
        {
            // Components navigation now uses direct properties instead of a runtime Style/Setter graph.
            foreach (string label in new[] { "Služby", "Ovladače", "Task Scheduler" })
            {
                var button = new Microsoft.UI.Xaml.Controls.Button { Content = label, Tag = label };
                ApplyPillButtonAppearance(button);
            }
        }).ConfigureAwait(false)) return;

        if (!CanCommitOverviewPrewarm(true, _section == "overview")) return;
        _actionButtonFactoriesPrewarmed = true;
    }

    private Task<bool> RunNormalPriorityFactoryPrewarmStageAsync(string stage, System.Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool ran = _section == "overview" && !_windowLifetimeCts.IsCancellationRequested;
                if (ran) action();
                LogService.Info("performance",
                    $"ACTION_BUTTON_FACTORY_PREWARM stage={stage} ms={sw.ElapsedMilliseconds} priority=Normal applied={ran}");
                tcs.TrySetResult(ran);
            }
            catch (System.Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);

        return tcs.Task;
    }

    // Smoke entry points are dispatched right after the window is created.
    // RootGrid.Loaded may still have its startup navigation pending; without
    // waiting, the smoke changes _section first and the startup navigation
    // then navigates a second time behind it, cancelling the first deferred
    // build. Wait for the real initial navigation so the measurement below
    // covers exactly one cold System navigation.
    private async Task WaitForInitialNavigationSmokeAsync()
    {
        for (int i = 0; i < 300 && !_initialSectionNavigationCompleted; i++)
            await Task.Delay(10);
        if (!_initialSectionNavigationCompleted)
            throw new System.InvalidOperationException(
                "Initial section navigation did not complete before the smoke started.");
    }

    internal async Task RunSystemColdRenderSmokeAsync()
    {
        await WaitForInitialNavigationSmokeAsync();
        if (_section != "overview")
            throw new System.InvalidOperationException("System cold render smoke expected Overview before navigation.");

        bool resourcesWereCold = !_virtualTweakResourcesPrewarmed;
        InvalidateSystemPageCache();
        // A fresh process starts with no warmed virtual resources. Track that
        // so the regression proves the intentional two-stage cold path:
        // one deferred turn for templates, one for catalog + virtual cards.
        long navigationStartTs = System.Diagnostics.Stopwatch.GetTimestamp();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("system");
        sw.Stop();
        long renderMs = sw.ElapsedMilliseconds;
        if (renderMs > 35)
            throw new System.InvalidOperationException($"System cold render-first foreground too slow: {renderMs} ms.");

        for (int i = 0; i < 80 && _systemPageCache == null; i++)
            await Task.Delay(25);
        if (_systemPageCache == null || _systemVirtualRowsCache == null)
            throw new System.InvalidOperationException("System cold render deferred root did not materialize.");
        int deferredTurns = _systemDeferredDispatchTurns;
        int expectedTurns = resourcesWereCold ? 2 : 1;
        if (deferredTurns != expectedTurns)
            throw new System.InvalidOperationException(
                $"System cold deferred materialization used {deferredTurns} dispatcher turns; expected {expectedTurns} (resourcesWereCold={resourcesWereCold}).");
        long deferredReadyMs = _systemDeferredReadyTimestamp == 0
            ? -1
            : (long)System.Diagnostics.Stopwatch.GetElapsedTime(navigationStartTs, _systemDeferredReadyTimestamp).TotalMilliseconds;
        int deferredAtRoot = _systemDeferredAtRootBuild;
        if (deferredAtRoot < 20)
            throw new System.InvalidOperationException($"System cold render deferred too little work: {deferredAtRoot} groups.");

        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        int remaining = GetDeferredVirtualGroupCount("system");
        if (remaining != 0)
            throw new System.InvalidOperationException($"System cold deferred groups incomplete: {remaining} remaining.");
        long groupsReadyMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(navigationStartTs).TotalMilliseconds;

        LogService.Info("performance",
            $"SYSTEM_COLD_RENDER_SMOKE_OK renderMs={renderMs} deferredAtRoot={deferredAtRoot} deferredRemaining={remaining} deferredReadyMs={deferredReadyMs} groupsReadyMs={groupsReadyMs} deferredTurns={deferredTurns}");
    }


}
