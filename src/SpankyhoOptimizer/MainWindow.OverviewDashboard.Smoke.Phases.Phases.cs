using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunStartupOverviewFitPhaseAsyncPhase()
    {
        // Validate the actual native controls under a taller simulated viewport,
        // then restore the real viewport before the final no-scroll check.
        // Pure release smoke only; no Windows settings or user window changes.
        if (_referenceCpuPlotHost != null && _cpuGauge != null &&
            _overviewInfoCardsGrid != null && _referenceNetworkPlotHost != null)
        {
            double available = _pageScroll.ViewportHeight;
            double actualContent = MeasurePageContentExtentHeight();
            if (available >= 590 && actualContent > 0)
            {
                double simulated = actualContent;
                for (int pass = 0; pass < 3 &&
                     FitReferenceOverviewToViewport(available + 100, simulated); pass++)
                {
                    PageHost.UpdateLayout();
                    simulated = MeasurePageContentExtentHeight();
                }
                double expandedChart = _referenceCpuPlotHost.Height;
                double expandedGauge = _cpuGauge.SparkHost.Height;
                double expandedInfo = _overviewInfoCardsGrid.MinHeight;
                if (expandedChart < ReferenceBasePlotHeight + 30 ||
                    expandedGauge < ReferenceBaseSparkHeight + 15 ||
                    expandedInfo < ReferenceBaseInfoHeight + 10 ||
                    Math.Abs(simulated - actualContent - 100) > 10)
                    throw new InvalidOperationException(
                        $"Overview tall-window distribution failed: chart={expandedChart:0.#}, gauge={expandedGauge:0.#}, info={expandedInfo:0.#}, growth={simulated-actualContent:0.#}.");
                for (int pass = 0; pass < 3 &&
                     FitReferenceOverviewToViewport(available, simulated); pass++)
                {
                    PageHost.UpdateLayout();
                    simulated = MeasurePageContentExtentHeight();
                }
            }
        }
        ApplyPageScrollPolicyNow();
        double fitViewport = _pageScroll.ViewportHeight;
        double fitContent = MeasurePageContentExtentHeight();
        LogService.Info("performance",
            $"OVERVIEW_VIEWPORT_FIT width={RootGrid.ActualWidth:0.#} height={RootGrid.ActualHeight:0.#} viewport={fitViewport:0.#} content={fitContent:0.#} scroll={_pageScroll.VerticalScrollMode}");
        if (_overviewInfoCardsGrid is not { Children.Count: 3 } ||
            _overviewLiveHost is not { Children.Count: 1 } ||
            _overviewInfoFlyout != null ||
            _overviewInfoCardsGrid.ActualHeight < 55)
            throw new InvalidOperationException(
                "Overview Systém/Stav/Changelog are not permanently visible.");
        if (RootGrid.ActualWidth >= 1024 && RootGrid.ActualHeight >= 740 &&
            (_pageScroll.VerticalScrollMode != ScrollMode.Disabled ||
             fitContent > fitViewport + 1 || fitViewport - fitContent > 12))
            throw new InvalidOperationException(
                $"Inline details don't fit without scrolling: viewport={fitViewport:0.#} content={fitContent:0.#}");
        LogService.Info("performance",
            $"STARTUP_OVERVIEW_VISUAL_SMOKE_OK roots={_overviewPageCache.Count} metrics={_overviewMetricsHost.Children.Count} live={_overviewLiveHost.Children.Count} stable=true heroUnderTitlebar=true inlineNoScroll=true");
    }
}

