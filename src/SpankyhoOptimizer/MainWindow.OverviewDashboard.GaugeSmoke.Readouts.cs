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
        var priorCpuFooter = _overviewCpuFooterText;
        var priorGpuFooter = _overviewGpuFooterText;
        var priorRamFooter = _overviewRamFooterText;
        var priorDiskFooter = _overviewDiskFooterText;
        var priorCpuFill = _overviewCpuFooterFill;
        var priorGpuFill = _overviewGpuFooterFill;
        var priorRamFill = _overviewRamFooterFill;
        var priorDiskFill = _overviewDiskFooterFill;
        var priorUptime = _overviewUptimeText;
        var priorFooterKey = _overviewLastFooterTextKey;
        var priorUptimeTarget = _overviewLastUptimeTextTarget;
        var priorUptimeMinute = _overviewLastUptimeMinute;
        try
        {
            _overviewCpuFooterText = new TextBlock();
            _overviewGpuFooterText = new TextBlock();
            _overviewRamFooterText = new TextBlock();
            _overviewDiskFooterText = new TextBlock();
            _overviewCpuFooterFill = new Border { Width = 0 };
            _overviewGpuFooterFill = new Border { Width = 0 };
            _overviewRamFooterFill = new Border { Width = 0 };
            _overviewDiskFooterFill = new Border { Width = 0 };
            _overviewUptimeText = new TextBlock();
            for (int i = 0; i < 12; i++)
            {
                UpdateOverviewFooterReadouts(28.25, 34.5, 53.75, 12.25);
                UpdateOverviewUptimeReadout();
            }
            long beforeFooterBytes = GC.GetAllocatedBytesForCurrentThread();
            var footerSw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 360; i++)
                UpdateOverviewFooterReadouts(28.25, 34.5, 53.75, 12.25);
            footerSw.Stop();
            LogService.Info("performance",
                $"OVERVIEW_FOOTER_STEADY_BENCH_OK frames=360 wallMs={footerSw.Elapsed.TotalMilliseconds:F3} allocatedB={GC.GetAllocatedBytesForCurrentThread() - beforeFooterBytes}");
            long beforeUptimeBytes = GC.GetAllocatedBytesForCurrentThread();
            var uptimeSw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 360; i++)
                UpdateOverviewUptimeReadout();
            uptimeSw.Stop();
            LogService.Info("performance",
                $"OVERVIEW_UPTIME_STEADY_BENCH_OK frames=360 wallMs={uptimeSw.Elapsed.TotalMilliseconds:F3} allocatedB={GC.GetAllocatedBytesForCurrentThread() - beforeUptimeBytes}");
            if (_overviewCpuFooterText.Text != $"{28.25:0}% využití" ||
                _overviewGpuFooterText.Text != $"{34.5:0}% využití" ||
                _overviewRamFooterText.Text != $"{53.75:0}% využití" ||
                _overviewDiskFooterText.Text != $"{12.25:0}% aktivita" ||
                string.IsNullOrWhiteSpace(_overviewUptimeText.Text))
                throw new InvalidOperationException("Overview footer/uptime labels lost steady live values.");
            UpdateOverviewFooterReadouts(double.NaN, double.PositiveInfinity,
                double.NegativeInfinity, null);
            if (_overviewCpuFooterText.Text != "Telemetrie CPU čeká…" ||
                _overviewGpuFooterText.Text != "Telemetrie GPU čeká…" ||
                _overviewRamFooterText.Text != "Telemetrie RAM čeká…" ||
                _overviewDiskFooterText.Text != "Telemetrie disku čeká…" ||
                _overviewCpuFooterFill.Width != 0 ||
                _overviewGpuFooterFill.Width != 0 ||
                _overviewRamFooterFill.Width != 0 ||
                _overviewDiskFooterFill.Width != 0)
                throw new InvalidOperationException("Overview nonfinite/missing footers retained stale text or width.");
            UpdateOverviewFooterReadouts(64, 31, 52, 9);
            if (_overviewCpuFooterText.Text != "64% využití" ||
                _overviewGpuFooterText.Text != "31% využití" ||
                _overviewRamFooterText.Text != "52% využití" ||
                _overviewDiskFooterText.Text != "9% aktivita" ||
                Math.Abs(_overviewCpuFooterFill.Width - 30.72) > .01)
                throw new InvalidOperationException("Overview footer recovery lost live text or bar width.");
            // Recreated native elements must receive values despite a matching
            // last-input cache; uptime also rebinds within the same minute.
            _overviewCpuFooterText = new TextBlock();
            _overviewGpuFooterText = new TextBlock();
            _overviewRamFooterText = new TextBlock();
            _overviewDiskFooterText = new TextBlock();
            _overviewUptimeText = new TextBlock();
            UpdateOverviewFooterReadouts(64, 31, 52, 9);
            UpdateOverviewUptimeReadout();
            if (_overviewCpuFooterText.Text != "64% využití" ||
                _overviewGpuFooterText.Text != "31% využití" ||
                _overviewRamFooterText.Text != "52% využití" ||
                _overviewDiskFooterText.Text != "9% aktivita" ||
                string.IsNullOrWhiteSpace(_overviewUptimeText.Text))
                throw new InvalidOperationException("Overview footer/uptime native rebuild cache failed.");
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

