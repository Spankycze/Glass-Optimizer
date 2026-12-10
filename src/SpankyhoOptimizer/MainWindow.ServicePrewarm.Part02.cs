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
        await RunVirtualResourcePrewarmSmokeAsyncPhase();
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
        await PrewarmVirtualControlFactoriesAfterFirstRenderAsyncPhase();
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


}
