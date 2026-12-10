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
        await PrewarmVirtualTweakPipelineAsyncPhase();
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

        await RunSystemColdRenderSmokeAsyncPhase(resourcesWereCold, navigationStartTs, renderMs);
    }


}
