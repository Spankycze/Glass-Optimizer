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
    internal async Task RunOverviewGaugeHotpathSmokeAsync(bool includeNativeBenchmark = false)
    {
        await MaterializeOverviewGaugesAsync();
        MeasureGaugeHotpath();
        VerifyGaugeFillRecovery();
        VerifyGaugeRollingWindow();
        VerifyGaugeSegments();
        VerifyGaugeResourcesAndNetwork();
        VerifyGaugeSkippedFrameLive();
        VerifyGaugeSlowTickRegression();
        RunGaugeNativeBenchmarkIfRequested(includeNativeBenchmark);
        LogService.Info("performance",
            "OVERVIEW_GAUGE_4S_CADENCE_SMOKE_OK telemetry2s=true lineFill4s=true history30=true nativeWritesSkipped=true");
        LogService.Info("performance",
            "OVERVIEW_GAUGE_RENDER_GUARD_OK steady=suppressed high=true normal=true unavailable=true recovered=true geometry=true sharedBrushes=true");

        VerifyGaugeNetworkSteadyRate();
        MeasureLegacyNetworkStatusStrip();
        MeasureDetachedOverviewReadouts();
        VerifyGaugeHeaderResilience();
    }

    // Slow GPU/disk sensors sample on the opposite 4-second phase from the
    // fast CPU/RAM history timer. A fresh slow sensor MUST repaint its own
    // native curve even when the fast chart cadence is not due.
    internal static bool OverviewGaugeSparkDue(bool freshSlowSample, bool historyChartTick) =>
        freshSlowSample || historyChartTick;
}
