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
        if (await PrewarmDriverGatePhaseAsync()) return;

        await Task.Yield();
        if (!await RunLowPriorityCommonControlPrewarmStageAsync("drivers-shell", () =>
        {
            PrewarmDriverShellPhase();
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
