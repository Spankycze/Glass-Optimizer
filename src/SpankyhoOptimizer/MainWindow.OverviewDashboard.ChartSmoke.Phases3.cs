using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunOverviewChartRenderPolicySmokePhase2(DateTime time, TimeSpan pixel60m)
    {
        if (!IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time.AddTicks(pixel60m.Ticks - 1), time, 60, 1, 48, time) ||
            IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time.AddTicks(pixel60m.Ticks), time, 60, 1, 48, time) ||
            IsOverviewChartRenderRedundant(time, 60, 1, 48,
                time, time, 60, 1, 48, default))
            throw new InvalidOperationException("Overview 60m horizontal-pixel refresh policy regressed.");

        // Native WinUI regression: same sensor readings must move to the left
        // when the displayed 5-minute clock window moves, preserving height.
        var history = new System.Collections.Generic.List<OverviewPerfSample>
        {
            new(time.AddSeconds(-60), 32, 10, 40, 12),
            new(time.AddSeconds(-58), 100, 15, 50, 14)
        };
        return RunOverviewChartRenderPolicySmokePhase(time, history);
    }
}
