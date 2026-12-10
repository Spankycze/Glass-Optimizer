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
    // One transient sensor failure used to end the worker for the whole
    // session: _liveMetricsCts stayed non-null, so no later start could
    // recreate it and Overview gauges froze until the app restarted.
    private async Task RunLiveMetricsLoopAsync(CancellationToken token)
    {
        int faults = 0;
        while (true)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                await RunLiveMetricsSamplingAsync(token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Only consecutive fast failures mean a crash loop; a run that
                // already sampled for a minute is treated as recovered.
                faults = System.Diagnostics.Stopwatch
                    .GetElapsedTime(started, System.Diagnostics.Stopwatch.GetTimestamp())
                    >= TimeSpan.FromMinutes(1) ? 1 : faults + 1;
                if (faults > LiveMetricsFaultRestarts)
                {
                    LogService.Info("performance",
                        "LIVE_METRICS_LOOP_DISABLED faults=" + faults + " " + ex.GetType().Name);
                    return;
                }
                LogService.Info("performance",
                    "LIVE_METRICS_LOOP_FAULT retry=" + faults + " " + ex.GetType().Name);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(faults * 5L), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    // A blocked dispatcher or quick hide/show can leave stale samples queued.
    // Discard data whose measurement is older than the network/CPU sampling
    // freshness horizon rather than letting it repaint a recently reopened UI.
    internal static bool IsOverviewLiveSampleFresh(long sampleTicks, long nowTicks) =>
        sampleTicks > 0 && nowTicks >= sampleTicks &&
        System.Diagnostics.Stopwatch.GetElapsedTime(sampleTicks, nowTicks) <= TimeSpan.FromSeconds(8);

    internal static bool ShouldPaintSlowSensorSample(
        long sampledGeneration, long paintedGeneration, bool firstActiveFrame) =>
        firstActiveFrame || sampledGeneration != paintedGeneration;

    private void QueueLiveMetricsUiUpdate(
        Action update, CancellationToken token, long sampleStartedTicks)
    {
        if (token.IsCancellationRequested || _windowLifetimeCts.IsCancellationRequested)
            return;
        var sample = new QueuedLiveMetricsUiSample(
            update, token, sampleStartedTicks,
            System.Threading.Volatile.Read(ref _navigationGeneration),
            System.Threading.Volatile.Read(ref _liveMetricsActivationEpoch));
        lock (_liveMetricsUiGate)
        {
            _latestLiveMetricsUiSample = sample;
            if (_liveMetricsUiEnqueued) return;
            _liveMetricsUiEnqueued = true;
        }

        if (DispatcherQueue.TryEnqueue(DrainLatestLiveMetricsUiUpdate)) return;
        // Dispatcher disposed during shutdown: do not retain the last UI tree.
        lock (_liveMetricsUiGate)
        {
            _latestLiveMetricsUiSample = null;
            _liveMetricsUiEnqueued = false;
        }
    }

    private void DrainLatestLiveMetricsUiUpdate()
    {
        QueuedLiveMetricsUiSample? sample;
        lock (_liveMetricsUiGate)
        {
            sample = _latestLiveMetricsUiSample;
            _latestLiveMetricsUiSample = null;
            _liveMetricsUiEnqueued = false;
        }
        if (sample is not { } latest ||
            latest.Token.IsCancellationRequested ||
            _windowLifetimeCts.IsCancellationRequested ||
            !_windowTelemetryActive || _section != "overview" ||
            latest.NavigationGeneration != _navigationGeneration ||
            latest.ActivationEpoch != _liveMetricsActivationEpoch ||
            !IsOverviewLiveSampleFresh(
                latest.StartedTicks, System.Diagnostics.Stopwatch.GetTimestamp()))
            return;
        latest.Update();
    }

    private double? ReadCpuUsage()
    {
        if (!RustNativeCore.TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user) ||
            idle > long.MaxValue || kernel > long.MaxValue || user > long.MaxValue)
        {
            _lastCpuKernel = 0; // Do not compare with counters from a prior failed read.
            return null;
        }
        long i = (long)idle, k = (long)kernel, u = (long)user;
        if (_lastCpuKernel == 0)
        {
            _lastCpuIdle = i; _lastCpuKernel = k; _lastCpuUser = u;
            return null; // One counter snapshot is not a CPU utilization sample.
        }
        long idleDelta = i - _lastCpuIdle;
        long kernelDelta = k - _lastCpuKernel;
        long userDelta = u - _lastCpuUser;
        _lastCpuIdle = i; _lastCpuKernel = k; _lastCpuUser = u;
        return ComputeOverviewCpuPercent(idleDelta, kernelDelta, userDelta);
    }

    internal static double? ComputeOverviewCpuPercent(
        long idleDelta, long kernelDelta, long userDelta)
    {
        if (idleDelta < 0 || kernelDelta < 0 || userDelta < 0 ||
            kernelDelta > long.MaxValue - userDelta)
            return null;
        long totalDelta = kernelDelta + userDelta;
        if (totalDelta <= 0 || idleDelta > totalDelta)
            return null; // Rollback/reset/invalid native counters, not 0% load.
        return Math.Clamp((totalDelta - idleDelta) * 100d / totalDelta, 0, 100);
    }

    private static (double? Percent, double UsedGb, double TotalGb) ReadRamSnapshot()
    {
        if (!RustNativeCore.TryReadMemoryStatus(
                out ulong totalBytes, out ulong availableBytes, out uint memoryLoad))
            return (null, 0, 0);
        return ComputeOverviewRamSnapshot(
            totalBytes, availableBytes, memoryLoad);
    }

    internal static (double? Percent, double UsedGb, double TotalGb)
        ComputeOverviewRamSnapshot(ulong totalBytes, ulong availableBytes, uint memoryLoad)
    {
        if (totalBytes == 0 || availableBytes > totalBytes || memoryLoad > 100)
            return (null, 0, 0);
        const double gb = 1024d * 1024d * 1024d;
        return (memoryLoad, (totalBytes - availableBytes) / gb, totalBytes / gb);
    }

    private static double? ReadDiskActivity() => DiskPdhUsageService.TryRead();

    private static double? ReadGpuUsage() => GpuPdhUsageService.TryRead();

    private FrameworkElement OverviewGlowIcon(string tag, double iconSize, SolidColorBrush accent)
    { return SectionIcon(tag, iconSize); }
    private static Brush? _overviewCardBackground;

    private static Brush OverviewCardBackgroundBrush()
    { return _darkTheme ? (_overviewCardBackground ??= GlassPanelBrush()) : SurfaceElevatedBrush(); }
    private static Brush OverviewNeonBorderBrush()
    { return _darkTheme ? (_overviewNeonBorder ??= GlassEdgeBrush()) : BorderThemeBrush(); }

    private void UpdateOverviewPerformanceChart()
    {
        if (_overviewCpuChartLine == null || _overviewGpuChartLine == null ||
            _overviewRamChartLine == null || _overviewDiskChartLine == null || _overviewRamChartFill == null)
            return;

        DateTime rightEdge = DateTime.UtcNow;
        DateTime cutoff = rightEdge.AddMinutes(-_overviewRangeMinutes);
        int first = FindFirstOverviewSampleAtOrAfter(_overviewPerfHistory, cutoff);
        int sourceCount = _overviewPerfHistory.Count - first;
        if (sourceCount <= 0)
        {
            _overviewCpuChartLine.Reset();
            _overviewGpuChartLine.Reset();
            _overviewRamChartLine.Reset();
            _overviewDiskChartLine.Reset();
            _overviewRamChartFill.Reset();
            _overviewChartLastRenderedSampleUtc = default;
            _overviewChartLastRenderedRightEdgeUtc = default;
            return;
        }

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
