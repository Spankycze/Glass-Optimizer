using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task MaterializeOverviewGaugesAsync()
    {
        // This isolated test can overlap initial startup navigation. Its
        // first deferred gauge factory may be canceled by the later Overview
        // activation; make one bounded fresh attempt before reporting failure.
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await ShowSectionAsync("overview");
            for (int i = 0; i < 40 &&
                (_cpuGauge == null || _ramGauge == null ||
                 _gpuGauge == null || _diskGauge == null ||
                 _referenceNetworkValue == null || _referenceChartCpu == null); i++)
                await Task.Delay(25);
            if (_cpuGauge != null && _ramGauge != null &&
                _gpuGauge != null && _diskGauge != null &&
                _referenceNetworkValue != null && _referenceChartCpu != null)
                break;
            if (attempt == 0)
                InvalidateOverviewPageCache(forceRelease: true);
        }
        if (_cpuGauge == null || _ramGauge == null || _gpuGauge == null || _diskGauge == null ||
            _referenceNetworkValue == null || _referenceChartCpu == null)
            throw new InvalidOperationException("Overview gauges or reference cards were not materialized.");
    }

    private void GaugeSmokeFrame()
    {
        AnimateGauge(_cpuGauge, 31);
        AnimateGauge(_ramGauge, 52);
        AnimateGauge(_gpuGauge, 40);
        AnimateGauge(_diskGauge, 12);
    }

    private void MeasureGaugeHotpath()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        for (int i = 0; i < 35; i++) GaugeSmokeFrame(); // warmed sample windows
        int initialRedraws = _cpuGauge.SparklineRedrawCount + _ramGauge.SparklineRedrawCount +
            _gpuGauge.SparklineRedrawCount + _diskGauge.SparklineRedrawCount;
        // Before measuring, ensure the native fill matches all four curves.
        foreach (var gauge in new[] { _cpuGauge, _ramGauge, _gpuGauge, _diskGauge })
            if (gauge.SparkFill == null || gauge.SparkFill.Points.Count != gauge.Sparkline.Points.Count + 2)
                throw new InvalidOperationException("Overview fill geometry not aligned with its sparkline.");
        long before = GC.GetAllocatedBytesForCurrentThread();
        process.Refresh();
        TimeSpan cpuStart = process.TotalProcessorTime;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 120; i++) GaugeSmokeFrame();
        sw.Stop();
        process.Refresh();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        int finalRedraws = _cpuGauge.SparklineRedrawCount + _ramGauge.SparklineRedrawCount +
            _gpuGauge.SparklineRedrawCount + _diskGauge.SparklineRedrawCount;
        if (finalRedraws != initialRedraws)
            throw new InvalidOperationException($"Steady gauges were unnecessarily redrawn: {finalRedraws - initialRedraws}.");
        LogService.Info("performance",
            $"OVERVIEW_GAUGE_HOTPATH_SMOKE_OK frames=120 gauges=4" +
            $" wallMs={sw.Elapsed.TotalMilliseconds:F2}" +
            $" cpuMs={(process.TotalProcessorTime - cpuStart).TotalMilliseconds:F2}" +
            $" allocatedBytes={allocated} wsMB={process.WorkingSet64 / 1048576d:F2}" +
            $" redraws={finalRedraws - initialRedraws} fillWritesSkipped={120 * 4 * 33}");
    }

    private void VerifyGaugeFillRecovery()
    {
        // The steady fast path must not mask an independently invalidated
        // native Polygon fill. A rebuilt fill and a new sample both re-enter
        // the full path, then subsequent equal frames remain allocation-free.
        _cpuGauge.SparkFill!.Points.Clear();
        int fillRecoveryBefore = _cpuGauge.SparklineRedrawCount;
        AnimateGauge(_cpuGauge, 31);
        if (_cpuGauge.SparklineRedrawCount != fillRecoveryBefore + 1 ||
            _cpuGauge.SparkFill.Points.Count != _cpuGauge.Sparkline.Points.Count + 2)
            throw new InvalidOperationException("Steady gauge failed to restore lost native fill.");
        int recoveredRedraws = _cpuGauge.SparklineRedrawCount;
        AnimateGauge(_cpuGauge, 31);
        if (_cpuGauge.SparklineRedrawCount != recoveredRedraws)
            throw new InvalidOperationException("Restored gauge redrew an identical second sample.");
    }

    private void VerifyGaugeRollingWindow()
    {
        // Verify changing data too: retaining WinUI point slots must preserve
        // the same line/fill polygon geometry under a rolling 30-sample window,
        // not just on the identical-value fast path above.
        int rollingRedrawsBefore = _cpuGauge.SparklineRedrawCount +
            _ramGauge.SparklineRedrawCount + _gpuGauge.SparklineRedrawCount +
            _diskGauge.SparklineRedrawCount;
        long rollingAllocatedStart = GC.GetAllocatedBytesForCurrentThread();
        var rollingWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int frame = 0; frame < 90; frame++)
        {
            AnimateGauge(_cpuGauge, (frame * 7) % 100);
            AnimateGauge(_ramGauge, (frame * 3 + 18) % 100);
            AnimateGauge(_gpuGauge, (frame * 11) % 100);
            AnimateGauge(_diskGauge, (frame * 5 + 2) % 100);
            foreach (var gauge in new[] { _cpuGauge, _ramGauge, _gpuGauge, _diskGauge })
            {
                if (gauge.Sparkline.Points.Count != gauge.Samples.Count ||
                    gauge.SparkFill?.Points.Count != gauge.Sparkline.Points.Count + 2 ||
                    gauge.Sparkline.Points.Any(point =>
                        !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
                    throw new InvalidOperationException(
                        "Rolling gauge geometry lost a point or an aligned fill.");
            }
        }
        rollingWatch.Stop();
        long rollingAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - rollingAllocatedStart;
        LogService.Info("performance",
            $"OVERVIEW_GAUGE_ROLLING_BENCH_OK frames=90 gauges=4 wallMs={rollingWatch.Elapsed.TotalMilliseconds:F3} allocatedB={rollingAllocatedBytes}");
        int rollingRedrawsAfter = _cpuGauge.SparklineRedrawCount +
            _ramGauge.SparklineRedrawCount + _gpuGauge.SparklineRedrawCount +
            _diskGauge.SparklineRedrawCount;
        if (rollingRedrawsAfter <= rollingRedrawsBefore)
            throw new InvalidOperationException(
                "Changing gauge samples failed to redraw native geometry.");
    }
}

