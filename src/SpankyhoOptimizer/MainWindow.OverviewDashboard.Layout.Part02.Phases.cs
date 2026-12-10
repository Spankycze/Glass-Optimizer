using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunOverviewCacheWarmPhaseAsync()
    {
        InvalidateOverviewPageCache(forceRelease: true);
        await ShowSectionAsync("overview");
        await ShowSectionAsync("settings");
        await ShowSectionAsync("overview"); // Canceled partial gauges must resume on cached return.
        await ShowSectionAsync("overview"); // A repeated visit must never schedule duplicate gauges.
        for (int i = 0; i < 40 && (_cpuGauge == null ||
             _overviewTelemetryGrid is not { Children.Count: 6 } ||
             _overviewInfoCardsGrid is not { Children.Count: 3 }); i++)
            await Task.Delay(25);
        if (_overviewPageCache == null || _overviewPageCache.Count == 0 || _overviewTextRefs == null || _cpuGauge == null ||
            _overviewMetricsHost == null || _overviewMetricsHost.Visibility != Visibility.Collapsed ||
            _overviewLiveHost is not { Children.Count: 1 } || _overviewInfoCardsGrid is not { Children.Count: 3 })
            throw new InvalidOperationException("Overview cache/deferred cards were not captured after first render.");

        VerifyOverviewLiquidCards();
        if (_overviewTelemetryGrid is not { Children.Count: 6 } || _referenceCpuPlotHost == null)
            throw new InvalidOperationException("Reference Overview must have chart and six live cards.");
        // Both column breakpoints are inside compact mode. Reflow a *live*
        // cached grid without recreating any of the six gauge UI elements.
        var responsiveGrid = _overviewTelemetryGrid;
        var retainedGauges = responsiveGrid.Children.ToArray();
        ReflowOverviewGaugeColumns(1304);
        if (!ReflowOverviewGaugeColumns(920) ||
            responsiveGrid.ColumnDefinitions.Count != 2 || responsiveGrid.RowDefinitions.Count != 3 ||
            ReflowOverviewGaugeColumns(920))
            throw new InvalidOperationException("Overview did not enter or retain its two-column cached layout.");
        for (int i = 0; i < retainedGauges.Length; i++)
            if (!ReferenceEquals(responsiveGrid.Children[i], retainedGauges[i]) ||
                Grid.GetColumn((FrameworkElement)retainedGauges[i]) != i % 2 || Grid.GetRow((FrameworkElement)retainedGauges[i]) != i / 2)
                throw new InvalidOperationException("Two-column reflow replaced or misplaced live gauges.");
        if (!ReflowOverviewGaugeColumns(1304) ||
            responsiveGrid.ColumnDefinitions.Count != 3 || responsiveGrid.RowDefinitions.Count != 2)
            throw new InvalidOperationException("Overview did not restore its three-column cached layout.");
        for (int i = 0; i < retainedGauges.Length; i++)
            if (!ReferenceEquals(responsiveGrid.Children[i], retainedGauges[i]) ||
                Grid.GetColumn((FrameworkElement)retainedGauges[i]) != i % 3 || Grid.GetRow((FrameworkElement)retainedGauges[i]) != i / 3)
                throw new InvalidOperationException("Three-column reflow replaced or misplaced live gauges.");
        ReflowOverviewGaugeColumns(RootGrid.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth);
        SchedulePageScrollPolicyRefresh();
        LogService.Info("performance", "OVERVIEW_RESPONSIVE_CACHE_SMOKE_OK columns=2,3 retainedGauges=6 rebuilt=0");
    }

    private async Task<long> RunOverviewCacheReusePhaseAsync()
    {
        return await RunOverviewCacheReusePhaseAsyncPhase();
    }

    private async Task RunOverviewCacheInteractionPhaseAsync(long attachMs)
    {
        VerifyOverviewInteractionSmoke();
        // Exercise the exact card the user sees, not just the reducer. These
        // values are injected only in the isolated release UI smoke process.
        UpdateReferenceTemperature(58, 46, 40, 1590);
        if (_referenceCpuTemperature?.Text != "58 °C" ||
            _referenceGpuTemperature?.Text != "46 °C" ||
            _referenceBoardTemperature?.Text != "40 °C" ||
            _referenceFanTelemetryText?.Text?.Contains("1590", StringComparison.Ordinal) != true ||
            _referenceSensorStatusText?.Text != "● Senzory: 3/3 dostupné")
            throw new InvalidOperationException("Temperature/board/fan Overview card is not populated.");
        // Same-state refresh must not replace any UI contents; a changed GPU
        // reading must update despite the retained visual-state shortcut.
        UpdateReferenceTemperature(58, 46, 40, 1590);
        UpdateReferenceTemperature(58, 47, 40, 1590);
        if (_referenceGpuTemperature?.Text != "47 °C")
            throw new InvalidOperationException("Temperature card ignored a changed GPU sensor.");
        UpdateReferenceTemperature(58, null, null, null);
        if (_referenceGpuTemperature?.Text != "—" ||
            _referenceBoardTemperature?.Text != "—" ||
            _referenceSensorStatusText?.Text != "● Senzory: 1/3 dostupné")
            throw new InvalidOperationException("Temperature card retained stale unavailable sensors.");
        UpdateReferenceTemperature(_referenceSensorCpu, _referenceSensorGpu,
            _referenceSensorBoard, _referenceSensorFanRpm);
        if (_overviewLiveHost is not { Children.Count: 1 } ||
            _overviewInfoCardsGrid is not { Children.Count: 3 } ||
            _overviewInfoFlyout != null)
            throw new InvalidOperationException(
                "System / Optimizer / Changelog must remain inside Overview, not a popup.");
        LogService.Info("performance", RunOverviewChartPointReuseSmoke());
        LogService.Info("performance", RunOverviewChartRenderPolicySmoke());
        LogService.Info("performance", RunOverviewHistoryEnvelopeSmoke());
        LogService.Info("performance", RunOverviewHistoryBatchParitySmoke());
        LogService.Info("performance", RunOverviewSegmentedChartSmoke());
        LogService.Info("performance", RunOverviewNativeFigureRetentionSmoke());
        LogService.Info("performance", RunOverviewOptionalTelemetrySmoke());
        LogService.Info("performance", RunOverviewRamValiditySmoke());
        LogService.Info("performance", RunOverviewHistoryLookupBenchmark());
        LogService.Info("performance", RunReferenceOverviewPolicySmoke());
        LogService.Info("performance", RunReferenceCpuGapSmoke());
        LogService.Info("performance", RunChangelogPagingPolicySmoke());
        LogService.Info("performance", RunOverviewPointCollectionBenchmark());
        LogService.Info("performance", RunOverviewNetworkPointReuseBenchmark());
        LogService.Info("performance", RunOverviewNetworkBaselineSmoke());
        LogService.Info("performance", RunOverviewNetworkContinuitySmoke());
        LogService.Info("performance", RunReferenceNetworkSparkReuseBenchmark());
        LogService.Info("performance", $"OVERVIEW_CACHE_SMOKE_OK attachMs={attachMs} elements={_overviewPageCache.Count}");
    }
}

