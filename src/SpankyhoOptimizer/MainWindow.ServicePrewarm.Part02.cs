using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal async Task RunVirtualResourcePrewarmSmokeAsync()
    {
        await WaitForInitialNavigationSmokeAsync();
        // Regression: a dispatcher callback may be skipped when navigation
        // leaves Overview between scheduling and running a prewarm stage.
        // Neither skipped stage nor departed page may assert cache readiness.
        if (CanCommitOverviewPrewarm(false, true) ||
            CanCommitOverviewPrewarm(true, false) ||
            CanCommitOverviewPrewarm(false, false) ||
            !CanCommitOverviewPrewarm(true, true))
            throw new System.InvalidOperationException(
                "Overview resource prewarm incorrectly commits a skipped stage.");
        if (!CanContinueOverviewPrewarm(true, true, true) ||
            CanContinueOverviewPrewarm(false, true, true) ||
            CanContinueOverviewPrewarm(true, false, true) ||
            CanContinueOverviewPrewarm(true, true, false) ||
            CanContinueOverviewPrewarm(false, false, true))
            throw new System.InvalidOperationException(
                "Overview prewarm continued without both prerequisite stages.");
        if (_section != "overview")
            throw new System.InvalidOperationException("Virtual resource smoke expected Overview before navigation.");
        // Synthetic stage actions exercise all three production gates without
        // creating controls or touching persisted/user system state.
        bool actionStageRan = false;
        bool driverStageRan = false;
        bool networkStageRan = false;
        if (!await RunNormalPriorityFactoryPrewarmStageAsync("smoke-action",
                () => actionStageRan = true) || !actionStageRan ||
            !await RunLowPriorityCommonControlPrewarmStageAsync("smoke-driver",
                () => driverStageRan = true) || !driverStageRan ||
            !await RunLowPriorityNetworkPrewarmStageAsync("smoke-network",
                () => networkStageRan = true) || !networkStageRan)
            throw new System.InvalidOperationException(
                "Overview prewarm stage did not confirm actual UI execution.");
        if (_virtualTweakResourcesPrewarmed || _virtualControlFactoriesPrewarmed)
            throw new System.InvalidOperationException("Virtual resources/factories were eagerly prewarmed during startup.");

        var onDemandWarm = System.Diagnostics.Stopwatch.StartNew();
        await PrewarmVirtualTweakPipelineAsync();
        long prewarmReadyMs = onDemandWarm.ElapsedMilliseconds;
        if (!_virtualTweakResourcesPrewarmed)
            throw new System.InvalidOperationException("On-demand virtual resource warmup did not complete.");
        if (!_virtualControlFactoriesPrewarmed)
            throw new System.InvalidOperationException("On-demand virtual control factory warmup did not complete.");
        if (!_actionButtonFactoriesPrewarmed)
            throw new System.InvalidOperationException("On-demand action button factory warmup did not complete.");
        if (!ReferenceEquals(SectionIconSource("gpu"), SectionIconSource("gpu")) ||
            !ReferenceEquals(SectionIconSource("drivers"), SectionIconSource("drivers")))
            throw new System.InvalidOperationException("Hardware icon source cache did not reuse warmed SVG sources.");

        InvalidateSystemPageCache();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("system");
        sw.Stop();
        long renderMs = sw.ElapsedMilliseconds;
        if (renderMs > 25)
            throw new System.InvalidOperationException($"Prewarmed System render-first foreground too slow: {renderMs} ms.");

        for (int i = 0; i < 80 && _systemPageCache == null; i++)
            await Task.Delay(25);
        if (_systemPageCache == null || _systemVirtualRowsCache == null)
            throw new System.InvalidOperationException("Prewarmed System deferred root did not materialize.");
        if (_systemDeferredDispatchTurns != 1)
            throw new System.InvalidOperationException(
                $"Prewarmed System deferred materialization used {_systemDeferredDispatchTurns} dispatcher turns; expected one.");
        if (_systemDeferredAtRootBuild < 20)
            throw new System.InvalidOperationException($"Prewarmed System deferred too little work: {_systemDeferredAtRootBuild} groups.");

        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await Task.Delay(25);
        int remaining = GetDeferredVirtualGroupCount("system");
        if (remaining != 0)
            throw new System.InvalidOperationException($"Prewarmed System deferred groups incomplete: {remaining} remaining.");

        LogService.Info("performance",
            $"VIRTUAL_RESOURCE_PREWARM_SMOKE_OK prewarmReadyMs={prewarmReadyMs} systemRenderMs={renderMs} deferredAtRoot={_systemDeferredAtRootBuild} deferredRemaining={remaining} deferredTurns={_systemDeferredDispatchTurns}");
    }

    private void PrewarmVirtualTweakResources()
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate");
            long templateMs = sw.ElapsedMilliseconds;

            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TaskRowTemplateV136");
            long taskTemplateMs = sw.ElapsedMilliseconds - templateMs;

            _ = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("StartupRowTemplateV209");
            long startupTemplateMs = sw.ElapsedMilliseconds - templateMs - taskTemplateMs;

            _ = UiResourceService.Get<Microsoft.UI.Xaml.Controls.ItemsPanelTemplate>("SpankyVirtualizingItemsPanel");
            long panelMs = sw.ElapsedMilliseconds - templateMs - taskTemplateMs - startupTemplateMs;

            _ = SectionIconSource("system");
            _ = SectionIconSource("privacy");
            _ = SectionIconSource("ui");
            _ = SectionIconSource("update");
            _ = SectionIconSource("gpu");
            _ = SectionIconSource("drivers");
            long iconsMs = sw.ElapsedMilliseconds - templateMs - taskTemplateMs - startupTemplateMs - panelMs;

            LogService.Info("performance",
                $"VIRTUAL_RESOURCE_PHASE templateMs={templateMs} taskTemplateMs={taskTemplateMs} startupTemplateMs={startupTemplateMs} panelMs={panelMs} iconsMs={iconsMs} totalMs={sw.ElapsedMilliseconds}");
        }
        catch (System.Exception ex) { LogService.Error("performance", "Virtual tweak resource prewarm failed", ex); }
    }

    private async Task PrewarmVirtualControlFactoriesAfterFirstRenderAsync()
    {
        try
        {
            // Split the WinUI factory warmup across dispatcher turns. The old single Normal-priority
            // callback could occupy the UI thread for 10-20 ms even though each individual step is small.
            await Task.Yield();
            if (_virtualControlFactoriesPrewarmed) return;

            var total = System.Diagnostics.Stopwatch.StartNew();
            Microsoft.UI.Xaml.UIElement? header = null;
            Microsoft.UI.Xaml.DataTemplate? rowTemplate = null;
            Microsoft.UI.Xaml.Controls.ItemsRepeater? repeater = null;

            if (!await RunVirtualControlPrewarmStageAsync("header", () =>
                header = CreateVirtualGroupHeader("PREWARM   •   0 TWEAKŮ")).ConfigureAwait(false)) return;

            if (!await RunVirtualControlPrewarmStageAsync("template", () =>
                rowTemplate = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate")).ConfigureAwait(false)) return;

            if (!await RunVirtualControlPrewarmStageAsync("repeater-ctor", () =>
                repeater = new Microsoft.UI.Xaml.Controls.ItemsRepeater()).ConfigureAwait(false)) return;

            // Match the production ItemsRepeater initialization order:
            // layout -> template -> source. The previous factory prewarm used
            // template -> source -> layout, exercising a different cold WinUI
            // dependency-property path than the first real System groups.
            if (!await RunVirtualControlPrewarmStageAsync("repeater-layout", () =>
            {
                repeater!.Layout = new Microsoft.UI.Xaml.Controls.StackLayout { Spacing = 6 };
                repeater.HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch;
            }).ConfigureAwait(false)) return;

            if (!await RunVirtualControlPrewarmStageAsync("repeater-template", () =>
                repeater!.ItemTemplate = rowTemplate).ConfigureAwait(false)) return;

            if (!await RunLowPriorityVirtualResourcePrewarmStageAsync("repeater-source", () =>
                repeater!.ItemsSource = new System.Collections.Generic.List<TweakVirtualRowViewModel>()).ConfigureAwait(false)) return;

            if (!await RunVirtualControlPrewarmStageAsync("expander", () =>
            {
                var expander = CreateVirtualGroupExpander(header!, repeater!);
                _ = expander is Microsoft.UI.Xaml.Controls.Expander control ? control.Content : (expander as Microsoft.UI.Xaml.Controls.Border)?.Child;
            }).ConfigureAwait(false)) return;

            if (!CanCommitOverviewPrewarm(true, _section == "overview")) return;
            _virtualControlFactoriesPrewarmed = true;
            LogService.Info("performance",
                $"VIRTUAL_CONTROL_PREWARM_SPLIT totalWallMs={total.ElapsedMilliseconds} priority=Normal stages=7");
        }
        catch (System.Exception ex)
        {
            LogService.Error("performance", "Virtual control factory prewarm failed", ex);
        }
    }

    private Task<bool> RunVirtualControlPrewarmStageAsync(string stage, System.Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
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

    private async Task PrewarmPowerCardFactoryAfterFirstRenderAsync()
    {
        if (_powerCardFactoryPrewarmed) return;

        // Power is not on the critical Overview -> tweak navigation path. Keep the
        // first post-render UI turns free for virtual tweak resources/factories.
        await Task.Delay(350).ConfigureAwait(false);
        if (_powerCardFactoryPrewarmed) return;

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                if (_powerCardFactoryPrewarmed)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                var sample = new PowerSettingState(
                    "prewarm",
                    "CPU prewarm",
                    "Factory prewarm only.",
                    "prewarm-group",
                    "prewarm-setting",
                    0,
                    1,
                    "0",
                    "1");
                _ = PowerSettingCard(sample);
                _powerCardFactoryPrewarmed = true;
                LogService.Info("performance", $"POWER_CARD_FACTORY_PREWARM ms={sw.ElapsedMilliseconds} priority=Low delayedMs=350");
                tcs.TrySetResult(true);
            }
            catch (System.Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
            return;

        await tcs.Task.ConfigureAwait(false);
    }

    private async Task PrewarmDriverUiFactoryAfterFirstRenderAsync()
    {
        if (_driverUiFactoryPrewarmed) return;

        // Give navigation its first second without unrelated WinUI factory
        // work. If the user already moved off Overview, do not warm drivers
        // behind the active page or block its first render.
        try { await Task.Delay(1000, _windowLifetimeCts.Token).ConfigureAwait(false); }
        catch (System.OperationCanceledException) { return; }
        if (_driverUiFactoryPrewarmed || _section != "overview") return;

        if (!await RunLowPriorityCommonControlPrewarmStageAsync("drivers-rows", () =>
        {
            PrewarmDriverRowsCache();
        }).ConfigureAwait(false)) return;
        if (_section != "overview" || _windowLifetimeCts.IsCancellationRequested) return;

        await Task.Yield();

        if (!await RunLowPriorityCommonControlPrewarmStageAsync("drivers-shell", () =>
        {
            var actions = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                Spacing = 8
            };
            actions.Children.Add(PrimaryQuickButton("Prewarm", () => Task.CompletedTask));
            _ = BuildSectionHero(
                "components",
                "DRIVER TWEAKS",
                "Ovladače",
                "Legacy a volitelné systémové ovladače",
                actions);

            var advisorBody = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 7 };
            advisorBody.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "Prewarm Advisor",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush()
            });
            advisorBody.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "HW-aware driver advisor factory prewarm",
                Foreground = TextSecondaryBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
            var advisorActions = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                Spacing = 8
            };
            advisorActions.Children.Add(PrimaryQuickButton("Prewarm", () => Task.CompletedTask));
            advisorBody.Children.Add(advisorActions);
            _ = BuildSectionSurface(
                "components",
                "HW-aware Advisor",
                "Služby • ovladače • tasky podle toho, co reálně používáš",
                advisorBody);

            _ = BuildPageSummaryStrip(
                ("Recommended", "0", "SpankyInfoBrush"),
                ("Načteno", "0/25", "SpankyInfoBrush"),
                ("Optimalizováno", "0", "SpankySuccessBrush"),
                ("Protected", "0", "SpankyWarningBrush"));

            var legacy = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 7 };
            legacy.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "RECOMMENDED 0 • UNSAFE 0 • ALREADY OPTIMIZED 0 • PROTECTED 0 • STAV 0/25",
                FontSize = 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
            _ = BuildSectionSurface(
                "components",
                "Volitelné legacy drivery",
                "Všechny možnosti jsou dostupné hned; vizuální řádky se vytváří jen podle potřeby.",
                legacy);
        }).ConfigureAwait(false)) return;
        if (_section != "overview" || _windowLifetimeCts.IsCancellationRequested) return;

        await Task.Yield();

        if (!await RunLowPriorityCommonControlPrewarmStageAsync("drivers-list", () =>
        {
            var rows = _driverRows ?? System.Array.Empty<TweakVirtualRowViewModel>();
            _ = new Microsoft.UI.Xaml.Controls.ListView
            {
                MaxHeight = 700,
                SelectionMode = Microsoft.UI.Xaml.Controls.ListViewSelectionMode.None,
                ItemsSource = rows,
                ItemTemplate = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate"),
                ItemsPanel = UiResourceService.Get<Microsoft.UI.Xaml.Controls.ItemsPanelTemplate>("SpankyVirtualizingItemsPanel")
            };
        }).ConfigureAwait(false)) return;
        if (!CanCommitOverviewPrewarm(true,
                _section == "overview" && !_windowLifetimeCts.IsCancellationRequested)) return;

        _driverUiFactoryPrewarmed = true;
        LogService.Info("performance", "DRIVER_UI_FACTORY_PREWARM staged=true");
    }

    private Task<bool> RunLowPriorityCommonControlPrewarmStageAsync(string stage, System.Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (_section != "overview" || _windowLifetimeCts.IsCancellationRequested)
                {
                    tcs.TrySetResult(false);
                    return;
                }
                RunWithNeutralPrewarmPalette(action);
                LogService.Info("performance", $"COMMON_CONTROL_FACTORY_PREWARM_STAGE stage={stage} ms={sw.ElapsedMilliseconds}");
                tcs.TrySetResult(true);
            }
            catch (System.Exception ex)
            {
                LogService.Error("performance", $"Common control factory prewarm stage failed: {stage}", ex);
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);

        return tcs.Task;
    }

    private Task<bool> RunLowPriorityNetworkPrewarmStageAsync(string stage, System.Action action)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                bool ran = _section == "overview" && !_windowLifetimeCts.IsCancellationRequested;
                if (ran) RunWithNeutralPrewarmPalette(action);
                LogService.Info("performance", $"NETWORK_UI_PREWARM_STAGE stage={stage} ms={sw.ElapsedMilliseconds} applied={ran}");
                tcs.TrySetResult(ran);
            }
            catch (System.Exception ex)
            {
                LogService.Error("performance", $"Network UI prewarm stage failed: {stage}", ex);
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);

        return tcs.Task;
    }
}
