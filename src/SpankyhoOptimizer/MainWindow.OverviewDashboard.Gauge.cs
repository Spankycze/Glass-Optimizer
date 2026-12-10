using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void AnimateGauge(GaugeRefs? refs, double? rawValue, bool refreshSpark = true)
    {
        if (refs == null) return;
        if (rawValue is not { } finiteValue || !double.IsFinite(finiteValue))
        {
            GaugeHandleMissingSample(refs);
            return;
        }
        var (labelsHandled, value, sampleCount, peak, min) = GaugeUpdateLabels(refs, finiteValue);
        if (labelsHandled) return;
        GaugeUpdateAppearance(refs, value);
        bool needsSparkPaint = GaugePaintSpark(refs, value, sampleCount, peak, min, refreshSpark);
        GaugeFinishUpdate(refs, value, needsSparkPaint);
    }

    private int _deferredTitleBarVisualsGeneration;


    private volatile bool _windowTelemetryActive = true;


    // Remain asleep while inactive, but resume the existing worker immediately
    // when Overview becomes visible or the app regains focus.
    private readonly SemaphoreSlim _liveMetricsWake = new(0, 1);


    private volatile bool _liveMetricsDiagnosticSuppressSlow;
    private volatile bool _liveMetricsDiagnosticSuppressUi;
    // Only the explicit one-shot CPU audit records native Overview UI phase timings.
    // No extra telemetry, logging or dispatcher work in normal app execution.
    private static readonly bool OverviewUiPhaseAudit = Array.Exists(
        Environment.GetCommandLineArgs(), argument =>
            string.Equals(argument, "--idle-cpu-smoke", StringComparison.OrdinalIgnoreCase));
}
