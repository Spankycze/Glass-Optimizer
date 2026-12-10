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
    private void InvalidateOverviewPageCache(bool forceRelease = false)
    {
        _overviewPageCache = null;
        _overviewTextRefs = null;
        _latestOverviewRamSample = null;
        _overviewGaugeHost = null;
        _overviewGaugeQueuedHost = null;
        _overviewGaugePanel = null;
        _overviewTelemetryGrid = null;
        _overviewMetricsHost = null;
        _overviewLiveHost = null;
        _overviewInfoFlyout = null;
        _overviewInfoCardsGrid = null;
        _overviewInfoButton = null;
        _overviewChangelogAction = null;
        _overviewCardsQueuedHost = null;
        _overviewPageCacheUsedAt = default;
        _overviewCacheCompact = false;

        _referenceCpuGlow?.Reset();
        _referenceCpuPlot?.Reset();
        _referenceCpuArea?.Reset();
        _referenceCpuGlow = null;
        _referenceVerticalGridLines.Clear();
        _referenceCpuPlot = null;
        _referenceCpuArea = null;
        _referenceCpuPlotHost = null;
        _referencePlotYTickLabels = null;
        _referencePlotYTicksHost = null;
        _referenceNetworkPlotHost = null;
        _referenceTemperatureRoot = null;
        _overviewInlineSecondHistory = null;
        _referenceBaseGaugeRowHeights = null;
        _referenceChartCpu = _referenceChartRam = _referenceChartGpu =
            _referenceChartDisk = _referenceChartNetwork = null;
        _referenceLeftUsage = null;
        _referenceNetworkValue = _referenceNetworkDetail = _referenceNetworkFoot = null;
        _referenceNetworkSpark = null;
        _referenceNetworkBlocks = null;
        _referenceNetworkLastLit = -1;
        _referenceNetworkHistory.Clear();
        _referenceTempBlocks = null;
        _referenceCpuTemperature = _referenceGpuTemperature = _referenceBoardTemperature = null;
        _referencePlotGridLines.Clear();
        _referenceLastPlotUtc = default;
        _referenceSensorCpu = _referenceSensorGpu = _referenceCpuClockMhz = _referenceSensorBoard = null;
        _referenceSensorFanRpm = null;
        _referenceLastRenderedTemperature = null;
        _referenceSensorStatusText = _referenceFanTelemetryText = null;
        _referenceLeftBlocks = null;
        _referenceLeftLastLit = -1;

        _overviewCpuChartLine?.Reset();
        _overviewGpuChartLine?.Reset();
        _overviewRamChartLine?.Reset();
        _overviewDiskChartLine?.Reset();
        _overviewRamChartFill?.Reset();
        _overviewCpuChartLine = null;
        _overviewGpuChartLine = null;
        _overviewRamChartLine = null;
        _overviewDiskChartLine = null;
        _overviewRamChartFill = null;
        _overviewCpuFooterText = _overviewGpuFooterText = _overviewRamFooterText = _overviewDiskFooterText = null;
        _overviewCpuFooterFill = _overviewGpuFooterFill = _overviewRamFooterFill = _overviewDiskFooterFill = null;
        _overviewUptimeText = null;
        _overviewLastFooterTextKey = null;
        _overviewLastUptimeTextTarget = null;
        _overviewLastUptimeMinute = -1;
        _overviewNetworkStatusText = null;
        _overviewNetworkSpeedText = null;
        _overviewLastNetworkStripKey = null;
        _overviewNetDownLine = null;
        _overviewNetUpLine = null;
        _overviewNetworkWasFlat = false;
        _overviewChangelogCaption = null;
        _overviewHistoryTimes = null;
        _overviewHistoryRows = null;
        _overviewSystemStatusText = null;
        _overviewDriverStatusText = null;
        _overviewHardwareCpuText = null;
        _overviewHardwareGpuText = null;
        _overviewHardwareRamText = null;
        _overviewHardwareDiskText = null;
        if (forceRelease || _section != "overview")
            ReleaseOverviewGaugeVisuals();
    }

    internal async Task RunOverviewCacheSmokeAsync()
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
        // The user's current compact Overview has one reference chart and one
        // network card, not duplicate detached legacy charts. Keep legacy
        // renderers available for other callers without running them live.
        if (_overviewCpuChartLine != null || _overviewNetDownLine != null ||
            _overviewNetUpLine != null || _overviewNetworkStatusText != null ||
            _overviewNetworkSpeedText != null)
            throw new InvalidOperationException(
                "Compact Overview unexpectedly materialized duplicate legacy chart/network visuals.");
        LogService.Info("performance", "OVERVIEW_LEGACY_HIDDEN_SKIP_SMOKE_OK performance=true network=true");
        // Stroke and glow must own distinct native PathGeometry/PointCollections.
        // Sharing WinUI geometry previously caused native failures.
        if (_referenceCpuPlot == null || _referenceCpuGlow == null ||
            ReferenceEquals(_referenceCpuPlot.Visual.Data, _referenceCpuGlow.Visual.Data))
            throw new InvalidOperationException("Reference plot strokes must own independent native geometries.");
        LogService.Info("regression", "REFERENCE_PLOT_INDEPENDENT_STROKES_OK");
        var firstRoot = _overviewPageCache[0];
        var firstCpuGauge = _cpuGauge;
        await ShowSectionAsync("settings");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("overview");
        long attachMs = sw.ElapsedMilliseconds;

        if (_overviewPageCache == null || _overviewTextRefs == null)
            throw new InvalidOperationException("Overview cache disappeared before reuse.");
        if (!ReferenceEquals(_overviewPageCache[0], firstRoot))
            throw new InvalidOperationException("Overview cached UI tree was rebuilt instead of reused.");
        if (!ReferenceEquals(_cpuGauge, firstCpuGauge))
            throw new InvalidOperationException("Overview gauge composition objects were rebuilt instead of reused.");
        if (!ContentStack.Children.Cast<UIElement>().Any(x => ReferenceEquals(x, firstRoot)))
            throw new InvalidOperationException("Overview cached root was not reattached.");
        if (attachMs > 25)
        {
            // A single scheduler/GC spike must not fail the release. Preserve the
            // 25 ms limit, but require the median of three measured cache hits to pass.
            long[] samples = { attachMs, 0, 0 };
            for (int sample = 1; sample < samples.Length; sample++)
            {
                await ShowSectionAsync("settings");
                sw.Restart();
                await ShowSectionAsync("overview");
                samples[sample] = sw.ElapsedMilliseconds;
            }
            Array.Sort(samples);
            LogService.Info("performance", $"OVERVIEW_CACHE_LATENCY_RECHECK medianMs={samples[1]} minMs={samples[0]} maxMs={samples[2]}");
            if (samples[1] > 25)
                throw new InvalidOperationException($"Overview cached navigation persistently slow: median {samples[1]} ms.");
        }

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
