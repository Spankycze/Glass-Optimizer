using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void UpdateOverviewPerformanceChartPhase(DateTime rightEdge, DateTime cutoff, int first, int sourceCount)
    {
        DateTime latestSample = _overviewPerfHistory[^1].Utc;
        if (IsOverviewChartRenderRedundant(latestSample, _overviewRangeMinutes, first, sourceCount,
                rightEdge, _overviewChartLastRenderedSampleUtc, _overviewChartLastRenderedRangeMinutes,
                _overviewChartLastRenderedFirst, _overviewChartLastRenderedSourceCount,
                _overviewChartLastRenderedRightEdgeUtc))
            return;

        // Use sample timestamps and preserve each bucket's extrema: a short
        // history must not stretch across 60 min or hide brief real spikes.
        RenderOverviewHistoryBatch(_overviewPerfHistory, first, cutoff, rightEdge,
            _overviewEnvelopeCursors, _overviewCpuChartLine, _overviewGpuChartLine,
            _overviewRamChartLine, _overviewDiskChartLine, _overviewRamChartFill);
        _overviewChartLastRenderedSampleUtc = latestSample;
        _overviewChartLastRenderedRightEdgeUtc = rightEdge;
        _overviewChartLastRenderedRangeMinutes = _overviewRangeMinutes;
        _overviewChartLastRenderedFirst = first;
        _overviewChartLastRenderedSourceCount = sourceCount;
    }
}
