using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task PrewarmVirtualControlFactoriesAfterFirstRenderAsyncPhase()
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
}

