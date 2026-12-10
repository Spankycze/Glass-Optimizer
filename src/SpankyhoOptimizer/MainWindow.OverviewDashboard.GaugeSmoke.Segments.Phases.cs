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

    private void VerifyGaugeSegmentsPhase()
    {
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
}
