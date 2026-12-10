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

    private void RunGaugeNativeBenchmarkIfRequested(bool includeNativeBenchmark)
    {
        // Detailed performance benchmarks belong ONLY to the dedicated
        // --overview-gauge-hotpath-smoke command. The full release UI smoke
        // keeps all behavioral assertions but must not inject 240 artificial
        // changing-value frames on four WinUI cards and distort A/B CPU.
        if (includeNativeBenchmark)
        {
            (int paints, double wallMs, long allocatedB) ProbeGaugeGeometryCadence(bool half)
            {
                GaugeRefs[] gauges = { _cpuGauge, _ramGauge, _gpuGauge, _diskGauge };
                int previousPaints = gauges.Sum(g => g.SparklineRedrawCount);
                long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                for (int frame = 0; frame < 120; frame++)
                    for (int g = 0; g < gauges.Length; g++)
                        AnimateGauge(gauges[g], (frame * (7 + g * 4) + g * 13 + 3) % 100,
                            !half || frame % 2 == 0);
                timer.Stop();
                return (gauges.Sum(g => g.SparklineRedrawCount) - previousPaints,
                    timer.Elapsed.TotalMilliseconds,
                    GC.GetAllocatedBytesForCurrentThread() - beforeBytes);
            }
            var everyTick = ProbeGaugeGeometryCadence(half: false);
            var everyOtherTick = ProbeGaugeGeometryCadence(half: true);
            if (everyTick.paints != 480 || everyOtherTick.paints != 240)
                throw new InvalidOperationException(
                    $"Gauge cadence expected 480 vs 240 native curve+fill frames: {everyTick.paints}/{everyOtherTick.paints}.");
            LogService.Info("performance",
                $"OVERVIEW_GAUGE_4S_BENCH_OK samples=120 gauges=4 fullPaints={everyTick.paints} halfPaints={everyOtherTick.paints} " +
                $"fullMs={everyTick.wallMs:F2} halfMs={everyOtherTick.wallMs:F2} " +
                $"fullAllocatedB={everyTick.allocatedB} halfAllocatedB={everyOtherTick.allocatedB}");
        }
    }

    private void VerifyGaugeNetworkSteadyRate()
    {
        // Smoke-only steady-rate network comparison, using the normal
        // visible reference card without any extra production polling.
        if (_referenceNetworkValue == null || _referenceNetworkDetail == null)
            throw new InvalidOperationException("Overview network card not materialized.");
        for (int i = 0; i < 35; i++)
            UpdateReferenceNetwork(18.25, 4.75, online: true);
        long networkBytesBefore = GC.GetAllocatedBytesForCurrentThread();
        var networkWatch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 180; i++)
            UpdateReferenceNetwork(18.25, 4.75, online: true);
        networkWatch.Stop();
        LogService.Info("performance",
            $"OVERVIEW_NETWORK_STEADY_BENCH_OK frames=180 wallMs={networkWatch.Elapsed.TotalMilliseconds:F3} allocatedB={GC.GetAllocatedBytesForCurrentThread() - networkBytesBefore}");
        if (_referenceNetworkValue.Text != FormatRate(23) ||
            _referenceNetworkDetail.Text != $"↓ {FormatRate(18.25)}  |  ↑ {FormatRate(4.75)}" ||
            _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Steady network labels/history incorrect.");
        UpdateReferenceNetwork(18.25, 4.75, online: false);
        if (_referenceNetworkValue.Text != "—" ||
            _referenceNetworkDetail.Text != "Síť odpojena" ||
            _referenceNetworkFoot?.Text != "Síť odpojena")
            throw new InvalidOperationException("Offline network labels were not refreshed.");
        UpdateReferenceNetwork(18.25, 4.75, online: true);
        if (_referenceNetworkValue.Text != FormatRate(23) ||
            _referenceNetworkDetail.Text != $"↓ {FormatRate(18.25)}  |  ↑ {FormatRate(4.75)}" ||
            _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Reconnected network labels/history were not restored.");
        UpdateReferenceNetwork(18.25, 4.75, online: true, adapterName: "Ethernet 2");
        if (_referenceNetworkFoot?.Text != "Ethernet 2")
            throw new InvalidOperationException("Measured NIC label was not displayed.");
        UpdateReferenceNetwork(18.25, 4.75, online: true, adapterName: "2 aktivní rozhraní");
        if (_referenceNetworkFoot?.Text != "2 aktivní rozhraní")
            throw new InvalidOperationException("Aggregated NIC traffic was incorrectly attributed to one adapter.");
        LogService.Info("performance",
            "OVERVIEW_NETWORK_TEXT_GUARD_OK steady=true offline=true reconnect=true multiNicLabel=true historyPreserved=true");

        // The 30-value rolling peak must expire on the exact frame it leaves
        // the history. Otherwise the 22 native segments stay nearly empty
        // long after an old high-traffic sample disappeared.
        UpdateReferenceNetwork(799, 1, online: true);
        for (int i = 0; i < 29; i++)
            UpdateReferenceNetwork(9, 1, online: true);
        if (_referenceNetworkLastLit != 0 || _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Network meter prematurely lost its rolling peak.");
        UpdateReferenceNetwork(9, 1, online: true);
        if (_referenceNetworkLastLit != 22 || _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Network meter retained a peak past the 30-sample window.");
        LogService.Info("performance", "OVERVIEW_NETWORK_PEAK_EXPIRY_SMOKE_OK window=30 stalePeak=false nativeSegments=22");

        // On an off-cadence sample, values/history/segments must update while
        // the existing native PointCollection is left untouched. The next
        // chart cadence must catch up with the latest rolling samples.
        if (_referenceNetworkSpark?.Parent is Canvas actualNetworkChart &&
            actualNetworkChart.ActualWidth >= 10)
        {
            var priorPoints = _referenceNetworkSpark.Points.ToArray();
            UpdateReferenceNetwork(77, 1, online: true, refreshSpark: false);
            if (_referenceNetworkHistory.Count != 30 ||
                _referenceNetworkValue?.Text != FormatRate(78) ||
                _referenceNetworkSpark.Points.Count != priorPoints.Length)
                throw new InvalidOperationException("Off-cadence network tick lost live telemetry.");
            for (int i = 0; i < priorPoints.Length; i++)
                if (_referenceNetworkSpark.Points[i] != priorPoints[i])
                    throw new InvalidOperationException("Off-cadence network tick mutated native geometry.");
            UpdateReferenceNetwork(77, 1, online: true, refreshSpark: true);
            if (_referenceNetworkSpark.Points.Count != _referenceNetworkHistory.Count ||
                _referenceNetworkLastSparkWidth != actualNetworkChart.ActualWidth)
                throw new InvalidOperationException("Network chart failed to catch up at its 4-second cadence.");
        }
        LogService.Info("performance",
            "OVERVIEW_NETWORK_CADENCE_SMOKE_OK live2s=true geometry4s=true history30=true");
    }

    private void MeasureLegacyNetworkStatusStrip()
    {
        // Smoke-only measurement of the legacy network status strip. Use
        // detached native labels to avoid interfering with the active Overview.
        var originalStatus = _overviewNetworkStatusText;
        var originalSpeed = _overviewNetworkSpeedText;
        var originalNextChartUtc = _overviewNextNetworkChartUtc;
        try
        {
            _overviewNetworkStatusText = new TextBlock();
            _overviewNetworkSpeedText = new TextBlock();
            _overviewNextNetworkChartUtc = DateTime.MaxValue;
            for (int i = 0; i < 15; i++)
                UpdateOverviewNetworkVisuals(12.5, 3.75, online: true);
            long stripBefore = GC.GetAllocatedBytesForCurrentThread();
            var stripWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 360; i++)
                UpdateOverviewNetworkVisuals(12.5, 3.75, online: true);
            stripWatch.Stop();
            LogService.Info("performance",
                $"OVERVIEW_NETWORK_STATUS_STEADY_BENCH_OK frames=360 wallMs={stripWatch.Elapsed.TotalMilliseconds:F3} allocatedB={GC.GetAllocatedBytesForCurrentThread() - stripBefore}");
            if (_overviewNetworkStatusText.Text != "Aktivní připojení" ||
                _overviewNetworkSpeedText.Text != $"↓ {FormatRate(12.5)}      ↑ {FormatRate(3.75)}")
                throw new InvalidOperationException("Legacy Overview network strip lost steady data.");
            UpdateOverviewNetworkVisuals(0, 0, online: false);
            if (_overviewNetworkStatusText.Text != "Síť odpojena")
                throw new InvalidOperationException("Legacy Overview network strip failed offline state.");
            UpdateOverviewNetworkVisuals(18.5, 2.25, online: true);
            if (_overviewNetworkStatusText.Text != "Aktivní připojení" ||
                _overviewNetworkSpeedText.Text != $"↓ {FormatRate(18.5)}      ↑ {FormatRate(2.25)}")
                throw new InvalidOperationException("Legacy Overview network strip failed reconnect.");
            // A recreated UI tree must not inherit the old label memo.
            _overviewNetworkStatusText = new TextBlock();
            _overviewNetworkSpeedText = new TextBlock();
            UpdateOverviewNetworkVisuals(18.5, 2.25, online: true);
            if (_overviewNetworkStatusText.Text != "Aktivní připojení" ||
                _overviewNetworkSpeedText.Text != $"↓ {FormatRate(18.5)}      ↑ {FormatRate(2.25)}")
                throw new InvalidOperationException("Legacy network strip memo masked rebuilt native labels.");
        }
        finally
        {
            _overviewNetworkStatusText = originalStatus;
            _overviewNetworkSpeedText = originalSpeed;
            _overviewNextNetworkChartUtc = originalNextChartUtc;
        }
    }
}

