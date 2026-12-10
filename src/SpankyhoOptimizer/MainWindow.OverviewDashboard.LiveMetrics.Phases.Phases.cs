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

    private (long UiPhaseStart, long AfterGauges) LiveMetricsGaugesPhase(bool refreshFastGauges, bool refreshOverviewChart, double? cpu, double? ram, (double? Percent, double UsedGb, double TotalGb) ramSample, double? sampledGpu, double? sampledDisk, long gpuSensorGeneration, long diskSensorGeneration, bool firstActiveSample)
    {
                    long uiPhaseStart = OverviewUiPhaseAudit
                        ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    if (refreshFastGauges)
                    {
                        AnimateGauge(_cpuGauge, cpu, refreshOverviewChart);
                        AnimateGauge(_ramGauge, ram, refreshOverviewChart);
                        _latestOverviewRamSample = ramSample;
                        UpdateOverviewRamSummary(ramSample);
                    }
                    // On resume first show the explicit "loading" state
                    // rather than retaining stale GPU/disk gauge readings.
                    // Normal PDH cadence remains every fourth second.
                    // GPU and disk are SAMPLED only on odd worker ticks
                    // (each 4 seconds). The shared CPU/RAM chart repaint
                    // flag is true on even ticks, so using that flag here
                    // starves subsequent GPU/disk sparklines of every fresh
                    // sensor reading. Their own sensor cadence already caps
                    // native geometry writes at once per 4 seconds.
                    bool gpuNeedsPaint = ShouldPaintSlowSensorSample(
                        gpuSensorGeneration, _paintedGpuSensorGeneration,
                        firstActiveSample || (_gpuGauge?.Samples.Count == 0 &&
                            _gpuGauge?.MissingSamples == 0));
                    if (_gpuGauge != null && gpuNeedsPaint)
                    {
                        AnimateGauge(_gpuGauge, sampledGpu,
                            OverviewGaugeSparkDue(gpuNeedsPaint, refreshOverviewChart));
                        _paintedGpuSensorGeneration = gpuSensorGeneration;
                    }
                    bool diskNeedsPaint = ShouldPaintSlowSensorSample(
                        diskSensorGeneration, _paintedDiskSensorGeneration,
                        firstActiveSample || (_diskGauge?.Samples.Count == 0 &&
                            _diskGauge?.MissingSamples == 0));
                    if (_diskGauge != null && diskNeedsPaint)
                    {
                        AnimateGauge(_diskGauge, sampledDisk,
                            OverviewGaugeSparkDue(diskNeedsPaint, refreshOverviewChart));
                        _paintedDiskSensorGeneration = diskSensorGeneration;
                    }
                    long afterGauges = OverviewUiPhaseAudit
                        ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        return (uiPhaseStart, afterGauges);
    }

    private void LiveMetricsOverviewPhase(bool activeOverview, double? cpu, double? ram, double? sampledGpu, double? sampledDisk, DateTime sampleUtc, bool refreshOverviewChart, (double DownMbps, double UpMbps, bool Online, bool BaselineReset, string AdapterLabel) networkRates, long uiPhaseStart, long afterGauges)
    {
                    if (activeOverview)
                    {
                        // The lower-bound search assumes chronological samples.
                        // Wall-clock correction after sleep/NTP can move backwards;
                        // discard the invalid time axis rather than showing stale
                        // future points or silently misplacing the cutoff.
                        if (_overviewPerfHistory.Count > 0 && sampleUtc < _overviewPerfHistory[^1].Utc)
                        {
                            _overviewPerfHistory.Clear();
                            _overviewNextHistoryPruneUtc = DateTime.MinValue;
                            _overviewChartLastRenderedSampleUtc = default;
                            _overviewChartLastRenderedRightEdgeUtc = default;
                            _overviewChartLastRenderedFirst = -1;
                        }
                        _overviewPerfHistory.Add(new OverviewPerfSample(sampleUtc, cpu, sampledGpu, ram, sampledDisk));
                        if (sampleUtc >= _overviewNextHistoryPruneUtc)
                        {
                            DateTime keepAfter = sampleUtc.AddMinutes(-65);
                            int expired = FindFirstOverviewSampleAtOrAfter(_overviewPerfHistory, keepAfter);
                            if (expired > 0) _overviewPerfHistory.RemoveRange(0, expired);
                            _overviewNextHistoryPruneUtc = sampleUtc.AddMinutes(1);
                        }
                        UpdateReferenceHeader(cpu, ram, sampledGpu, sampledDisk, refreshOverviewChart);
                        // The active reference Overview has its own live 60-second
                        // chart. Skip the detached legacy chart path entirely;
                        // if a legacy host is reintroduced, retain its cadence.
                        if (refreshOverviewChart && _overviewCpuChartLine != null)
                            UpdateOverviewPerformanceChart();
                        long afterCharts = OverviewUiPhaseAudit
                            ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;

                        UpdateOverviewFooterReadouts(cpu, sampledGpu, ram, sampledDisk);
                        UpdateOverviewUptimeReadout();
                        if (networkRates.BaselineReset)
                            ResetOverviewNetworkHistory();
                        // The current Overview uses the reference network chart.
                        // Legacy strip/plot elements are null on that page;
                        // avoid filling unused rolling queues every four seconds.
                        if (_overviewNetworkStatusText != null ||
                            _overviewNetworkSpeedText != null ||
                            _overviewNetDownLine != null ||
                            _overviewNetUpLine != null)
                            UpdateOverviewNetworkVisuals(networkRates.DownMbps,
                                networkRates.UpMbps, networkRates.Online);
                        UpdateReferenceNetwork(networkRates.DownMbps, networkRates.UpMbps,
                            networkRates.Online, refreshOverviewChart, networkRates.AdapterLabel);
                        long afterNetwork = OverviewUiPhaseAudit
                            ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                        UpdateReferenceTemperature(_referenceSensorCpu, _referenceSensorGpu,
                            _referenceSensorBoard, _referenceSensorFanRpm);
                        if (OverviewUiPhaseAudit)
                        {
                            long afterTemperature = System.Diagnostics.Stopwatch.GetTimestamp();
                            double Ms(long a, long b) =>
                                System.Diagnostics.Stopwatch.GetElapsedTime(a, b).TotalMilliseconds;
                            LogService.Info("performance",
                                $"OVERVIEW_UI_PHASE gaugesMs={Ms(uiPhaseStart, afterGauges):F2} " +
                                $"chartsMs={Ms(afterGauges, afterCharts):F2} " +
                                $"networkMs={Ms(afterCharts, afterNetwork):F2} " +
                                $"temperatureMs={Ms(afterNetwork, afterTemperature):F2} " +
                                $"totalMs={Ms(uiPhaseStart, afterTemperature):F2}");
                        }
                    }
    }
}

