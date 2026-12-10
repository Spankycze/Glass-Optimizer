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

    private static void VerifyGaugeSegmentLevel(GaugeRefs refs, double value, string phase)
    {
        if (refs.TrackHost is not Grid grid || grid.Children.Count != 22)
            throw new InvalidOperationException("Overview segment grid missing: " + phase);
        int lit = Math.Clamp((int)Math.Round(value * grid.Children.Count / 100), 0, grid.Children.Count);
        for (int i = 0; i < grid.Children.Count; i++)
        {
            if (grid.Children[i] is not Border block ||
                Math.Abs(block.Opacity - (i < lit ? 1d : .27d)) > .001)
                throw new InvalidOperationException($"Segment opacity mismatch {phase}: index={i} lit={lit}.");
        }
    }

    private void VerifyGaugeSegments()
    {
        // Validate the final value of each real, visible 22-segment grid, not
        // merely the counters/underlying sparklines. The optimized update
        // range must light and dim exactly the same blocks as before.
        VerifyGaugeSegmentLevel(_cpuGauge, 23, "cpu-rolling");
        VerifyGaugeSegmentLevel(_ramGauge, 85, "ram-rolling");
        VerifyGaugeSegmentLevel(_gpuGauge, 79, "gpu-rolling");
        VerifyGaugeSegmentLevel(_diskGauge, 47, "disk-rolling");

        AnimateGauge(_cpuGauge, 97);
        VerifyGaugeSegmentLevel(_cpuGauge, 97, "cpu-high");
        if (_cpuGauge.LastAppearance != 2 || _cpuGauge.StatusText.Text != "HIGH")
            throw new InvalidOperationException("High telemetry state did not update.");
        // An existing segment must retain its WinUI animation across rapid
        // HIGH -> NORMAL changes rather than creating a new Storyboard.
        if (_cpuGauge.TrackHost is not Grid cpuTrack ||
            cpuTrack.Children[15] is not Border cpuSegment ||
            !_referenceSegmentAnimations.TryGetValue(cpuSegment, out var cachedAnimation))
            throw new InvalidOperationException("Reference segment animation cache not primed.");
        AnimateGauge(_cpuGauge, 31);
        if (!_referenceSegmentAnimations.TryGetValue(cpuSegment, out var retainedAnimation) ||
            !ReferenceEquals(cachedAnimation, retainedAnimation))
            throw new InvalidOperationException("Reference segment animation was allocated again.");
        if (_cpuGauge.LastAppearance != 0 || _cpuGauge.StatusText.Text != "NORMAL")
            throw new InvalidOperationException("Normal telemetry state did not recover.");
        _cpuGauge.Sparkline.Points.Clear(); // simulate invalidated visual after layout
        int priorRecoveryRedraws = _cpuGauge.SparklineRedrawCount;
        AnimateGauge(_cpuGauge, 31);
        if (_cpuGauge.Sparkline.Points.Count != _cpuGauge.Samples.Count ||
            _cpuGauge.SparkFill?.Points.Count != _cpuGauge.Sparkline.Points.Count + 2 ||
            _cpuGauge.SparklineRedrawCount != priorRecoveryRedraws + 1)
            throw new InvalidOperationException("Gauge line/fill geometry was not restored after invalidation.");
        // Invalid non-finite samples must be treated as unavailable, never
        // passed to segment geometry or left rendered as live sensor values.
        AnimateGauge(_gpuGauge, double.NaN);
        AnimateGauge(_gpuGauge, null);
        AnimateGauge(_gpuGauge, double.PositiveInfinity);
        if (_gpuGauge.LastAppearance != 4 || _gpuGauge.StatusText.Text != "NEDOSTUPNÉ")
            throw new InvalidOperationException("Missing telemetry state was not shown.");
        if (_gpuGauge.Samples.Count != 0 || _gpuGauge.Sparkline.Points.Count != 0 ||
            _gpuGauge.SparkFill?.Points.Count != 0 || _gpuGauge.ValueText.Text != "—")
            throw new InvalidOperationException("Unavailable GPU left stale samples or visible sparkline.");
        VerifyGaugeSegmentLevel(_gpuGauge, 0, "gpu-unavailable");
        AnimateGauge(_gpuGauge, 40);
        VerifyGaugeSegmentLevel(_gpuGauge, 40, "gpu-recovered");
        if (_gpuGauge.LastAppearance != 0 || _gpuGauge.StatusText.Text != "NORMAL" ||
            _gpuGauge.Samples.Count != 1 ||
            _gpuGauge.SparkFill?.Points.Count != _gpuGauge.Sparkline.Points.Count + 2)
            throw new InvalidOperationException("Recovered telemetry state/first sample was not restored.");
    }

    private static void VerifyGaugeResources(GaugeRefs gauge)
    {
        if (gauge.TrackHost is not Grid track ||
            track.Children.Count != 22 ||
            track.Children[0] is not Border first ||
            first.BorderBrush is not SolidColorBrush brush ||
            gauge.SparkHost.Clip is not RectangleGeometry)
            throw new InvalidOperationException("Overview gauge resources missing.");
        for (int i = 1; i < track.Children.Count; i++)
            if (track.Children[i] is not Border segment ||
                !ReferenceEquals(brush, segment.BorderBrush))
                throw new InvalidOperationException("Overview gauge replicated native segment border brushes.");
    }

    private void VerifyGaugeResourcesAndNetwork()
    {
        // Verify that the real 22-segment cards use one shared immutable
        // border brush, not a separate native brush for every segment.
        VerifyGaugeResources(_cpuGauge);
        VerifyGaugeResources(_ramGauge);
        VerifyGaugeResources(_gpuGauge);
        VerifyGaugeResources(_diskGauge);
        if (_referenceNetworkBlocks is not { Length: 22 } networkSegments ||
            networkSegments[0].BorderBrush is not SolidColorBrush networkBrush ||
            networkSegments.Any(b => !ReferenceEquals(b.BorderBrush, networkBrush)))
            throw new InvalidOperationException("Overview network meter replicated its native segment brushes.");
    }

    private void VerifyGaugeSkippedFrameLive()
    {
        // A skipped native frame must keep the rolling 2-second samples,
        // numeric readout, trend and 22 LEDs live, then repaint BOTH line
        // and fill on the existing 4-second cadence. No new runtime probe.
        foreach (GaugeRefs gauge in new[] { _cpuGauge, _ramGauge, _gpuGauge, _diskGauge })
        {
            for (int i = 0; i < 33; i++)
                AnimateGauge(gauge, 35 + i % 7);
            if (gauge.Sparkline.Points.Count != 30 ||
                gauge.SparkFill?.Points.Count != 32)
                throw new InvalidOperationException("Gauge cadence smoke requires warmed line/fill.");
            var beforePoints = gauge.Sparkline.Points.ToArray();
            int beforePaints = gauge.SparklineRedrawCount;
            AnimateGauge(gauge, 92, refreshSpark: false);
            if (gauge.SparklineRedrawCount != beforePaints ||
                gauge.CurrentValue != 92 || gauge.Samples.Count != 30 ||
                gauge.ValueText.Text != "92%" ||
                gauge.Sparkline.Points.Count != beforePoints.Length)
                throw new InvalidOperationException("Gauge off-cadence telemetry or native paint mutated.");
            for (int i = 0; i < beforePoints.Length; i++)
                if (gauge.Sparkline.Points[i] != beforePoints[i])
                    throw new InvalidOperationException("Off-cadence gauge wrote native curve points.");
            VerifyGaugeSegmentLevel(gauge, 92, "cadence-live");
            AnimateGauge(gauge, 73, refreshSpark: true);
            if (gauge.SparklineRedrawCount != beforePaints + 1 ||
                gauge.SparkFill?.Points.Count != gauge.Sparkline.Points.Count + 2 ||
                gauge.Sparkline.Points.Any(point =>
                    !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
                throw new InvalidOperationException("On-cadence gauge failed to repaint curve/fill.");
        }
    }

    private void VerifyGaugeSlowTickRegression()
    {
        // Regression: tick 1/3/5 is the slow GPU/disk sample, while the
        // historical chart's native redraw tick is 0/2/4. If a future change
        // applies only the latter to all gauges, slow sensor charts freeze.
        for (int cycle = 0; cycle < 6; cycle++)
        {
            bool slowDue = cycle > 0 && cycle % 2 == 1;
            bool historyDue = cycle % 2 == 0;
            if (OverviewGaugeSparkDue(slowDue, historyDue) !=
                (slowDue || historyDue))
                throw new InvalidOperationException("Gauge slow-sensor/chart phase policy is incorrect.");
            if (slowDue && !OverviewGaugeSparkDue(true, false))
                throw new InvalidOperationException("GPU/disk spark was skipped on a fresh 4-second sensor tick.");
        }
        int gpuBeforeSlow = _gpuGauge.SparklineRedrawCount;
        int diskBeforeSlow = _diskGauge.SparklineRedrawCount;
        AnimateGauge(_gpuGauge, 51, OverviewGaugeSparkDue(true, false));
        AnimateGauge(_diskGauge, 29, OverviewGaugeSparkDue(true, false));
        AnimateGauge(_gpuGauge, 64, OverviewGaugeSparkDue(true, false));
        AnimateGauge(_diskGauge, 39, OverviewGaugeSparkDue(true, false));
        if (_gpuGauge.SparklineRedrawCount != gpuBeforeSlow + 2 ||
            _diskGauge.SparklineRedrawCount != diskBeforeSlow + 2)
            throw new InvalidOperationException("Two consecutive slow PDH ticks did not repaint GPU/disk sparklines.");
        LogService.Info("performance", "OVERVIEW_GPU_DISK_SPARK_PHASE_SMOKE_OK slowTicks=2 nativePaints=2 cpuChartPhase=opposite");
    }
}

