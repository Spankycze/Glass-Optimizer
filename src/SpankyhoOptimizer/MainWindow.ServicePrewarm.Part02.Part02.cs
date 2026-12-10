using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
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
