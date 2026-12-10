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
        await RunOverviewCacheWarmPhaseAsync();
        long attachMs = await RunOverviewCacheReusePhaseAsync();
        await RunOverviewCacheInteractionPhaseAsync(attachMs);
    }
}
