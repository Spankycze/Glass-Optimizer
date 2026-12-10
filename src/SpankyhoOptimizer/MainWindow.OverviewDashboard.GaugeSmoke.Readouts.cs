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

    private void MeasureDetachedOverviewReadouts()
    {
        // Detached native readouts only. Measure the same actual four-footer
        // and uptime paths used by Overview without touching visible state.
        var (priorCpuFooter, priorGpuFooter, priorRamFooter, priorDiskFooter, priorCpuFill, priorGpuFill, priorRamFill, priorDiskFill, priorUptime, priorFooterKey, priorUptimeTarget, priorUptimeMinute) = MeasureDetachedPriorsPhase();
        try
        {
            MeasureDetachedSteadyPhase();
            MeasureDetachedRecoveryPhase();
        }
        finally
        {
            _overviewCpuFooterText = priorCpuFooter;
            _overviewGpuFooterText = priorGpuFooter;
            _overviewRamFooterText = priorRamFooter;
            _overviewDiskFooterText = priorDiskFooter;
            _overviewCpuFooterFill = priorCpuFill;
            _overviewGpuFooterFill = priorGpuFill;
            _overviewRamFooterFill = priorRamFill;
            _overviewDiskFooterFill = priorDiskFill;
            _overviewUptimeText = priorUptime;
            _overviewLastFooterTextKey = priorFooterKey;
            _overviewLastUptimeTextTarget = priorUptimeTarget;
            _overviewLastUptimeMinute = priorUptimeMinute;
        }
    }

    private void VerifyGaugeHeaderResilience()
    {
        // Existing UI smoke only: quantify repeat header work without
        // changing live telemetry frequency or adding runtime diagnostics.
        for (int i = 0; i < 15; i++)
            UpdateReferenceHeader(31.25, 52.5, 40.75, 12.5);
        long headerBefore = GC.GetAllocatedBytesForCurrentThread();
        var headerWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 360; i++)
            UpdateReferenceHeader(31.25, 52.5, 40.75, 12.5);
        headerWatch.Stop();
        LogService.Info("performance",
            $"OVERVIEW_REFERENCE_HEADER_STEADY_BENCH_OK frames=360 wallMs={headerWatch.Elapsed.TotalMilliseconds:F3} allocatedB={GC.GetAllocatedBytesForCurrentThread() - headerBefore}");
        if (_referenceChartCpu?.Text != $"{31.25:0} %" ||
            _referenceChartRam?.Text != $"{52.5:0} %" ||
            _referenceChartGpu?.Text != $"{40.75:0} %" ||
            _referenceChartDisk?.Text != $"{12.5:0} %" ||
            _referenceLeftUsage?.Text != $"{31.25:0} %")
            throw new InvalidOperationException(
                $"Reference header stable labels mismatch cpu={_referenceChartCpu?.Text} ram={_referenceChartRam?.Text} gpu={_referenceChartGpu?.Text} disk={_referenceChartDisk?.Text} left={_referenceLeftUsage?.Text}.");
        UpdateReferenceHeader(double.NaN, double.PositiveInfinity, double.NaN, double.NegativeInfinity);
        if (_referenceChartCpu?.Text != "—" || _referenceChartRam?.Text != "—" ||
            _referenceChartGpu?.Text != "—" || _referenceChartDisk?.Text != "—" ||
            _referenceLeftUsage?.Text != "—")
            throw new InvalidOperationException("Nonfinite reference header telemetry rendered as live values.");
        UpdateReferenceHeader(80, 79, 78, 77);
        if (_referenceChartCpu?.Text != "80 %" || _referenceChartRam?.Text != "79 %" ||
            _referenceChartGpu?.Text != "78 %" || _referenceChartDisk?.Text != "77 %" ||
            _referenceLeftUsage?.Text != "80 %")
            throw new InvalidOperationException("Reference header failed to recover after sensor loss.");
        LogService.Info("performance",
            "OVERVIEW_REFERENCE_HEADER_GUARD_OK steady=true missingNonfinite=true recovered=true chartPreserved=true");
    }
}

