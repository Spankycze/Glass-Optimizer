using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task PrewarmVirtualTweakResourcesEarlyAsyncPhase(System.Diagnostics.Stopwatch total)
    {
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
}
