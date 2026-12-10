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

    private async Task<(int Tick, double? Gpu, double? Disk, bool ActiveOverview, bool Continue)> LiveMetricsIdleGateAsync(
        int tick, double? gpu, double? disk, CancellationToken token)
    {
            bool onOverview = _section == "overview";
            bool activeOverview = onOverview && _windowTelemetryActive;
            if (!activeOverview)
            {
                // Restart the sampling schedule after returning: do not burn an
                // expensive GPU/disk PDH sample immediately merely because many
                // inactive wake cycles have elapsed.
                tick = 0;
                // Invalidate old readings: the first frame after activation
                // must not present a GPU/disk value from minutes ago, or use
                // a CPU delta accumulated throughout the inactive period.
                gpu = null;
                disk = null;
                _lastCpuKernel = 0;
                // Fully idle when Overview is hidden or the window is inactive. No hardware
                // probes/UI work is needed here; wake only occasionally to notice reactivation.
                // A ten-second timer only applies while actually idle. A UI
                // activation/navigation signal wakes immediately with no polling.
                await _liveMetricsWake.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
                return (0, null, null, activeOverview, true);
            }
        return (tick, gpu, disk, activeOverview, false);
    }

    private (double? Gpu, double? Disk, int Tick, long SampleStartedTicks, DateTime SampleUtc, double? Cpu, double? Ram, (double DownMbps, double UpMbps, bool Online, bool BaselineReset, string AdapterLabel) NetworkRates, (double? Percent, double UsedGb, double TotalGb) RamSample, double? SampledGpu, double? SampledDisk, bool RefreshFastGauges, bool RefreshOverviewChart, bool GpuMetricsSample, bool DiskMetricsSample, long GpuSensorGeneration, long DiskSensorGeneration, bool FirstActiveSample) SampleLiveMetricsTick(int tick, double? gpu, double? disk)
    {
            long sampleStartedTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            // Record the time of observation on the sensor worker, not when
            // the WinUI dispatcher happens to consume a queued sample.
            DateTime sampleUtc = DateTime.UtcNow;
            double? cpu = ReadCpuUsage();
            var ramSample = ReadRamSnapshot();
            double? ram = ramSample.Percent;
            var networkRates = ReadNetworkRates();
            // Initialize native counters on the worker after first paint (~2 s).
            // Never run the measured cold PDH initialization on the UI thread.
            // Native GPU/disk performance counters are more expensive than CPU/RAM samples.
            // Poll them every other active iteration (4 s); CPU/RAM remain at 2 s.
            bool firstActiveSample = tick == 0;
            bool slowMetricsTick = tick >= 1 && tick % 2 == 1 && !_liveMetricsDiagnosticSuppressSlow;
            bool gpuMetricsSample = slowMetricsTick;
            bool diskMetricsSample = slowMetricsTick;
            if (diskMetricsSample)
            {
                disk = ReadDiskActivity();
                System.Threading.Interlocked.Increment(ref _latestDiskSensorGeneration);
            }
            if (gpuMetricsSample)
            {
                gpu = ReadGpuUsage();
                System.Threading.Interlocked.Increment(ref _latestGpuSensorGeneration);
            }
            // Sample on first active Overview frame, retry at 4 and 8 seconds
            // in case an elevated bridge is still starting, then every 16s.
            // No extra worker process or sampler is scheduled.
            if (OverviewTemperatureReadingPolicy.ShouldRead(tick))
            {
                var sensor = HardwareTelemetryBridgeService.TryReadFresh(TimeSpan.FromSeconds(15));
                FanAgentHealth? fan = FanProfileService.ReadHealthStatus();
                if (fan != null && (!fan.Healthy ||
                    !OverviewTemperatureReadingPolicy.IsFresh(
                        fan.UpdatedUtc, sampleUtc, TimeSpan.FromSeconds(15))))
                    fan = null;
                _referenceSensorCpu = OverviewTemperatureReadingPolicy.SelectCpu(
                    sensor?.CpuTempC, fan?.CpuTempC);
                _referenceSensorBoard = OverviewTemperatureReadingPolicy.ValidTemperature(
                    sensor?.MotherboardTempC);
                _referenceSensorFanRpm = fan?.HidOk == true
                    ? OverviewTemperatureReadingPolicy.AverageActiveFanRpm(fan.Rpms)
                    : null;
                _referenceCpuClockMhz = sensor?.EffectiveClockMHz ??
                    fan?.EffectiveClockMHz;
                try
                {
                    // A broken NVML result such as 0/200C must not mask a
                    // valid LibreHardwareMonitor GPU fallback.
                    _referenceSensorGpu = OverviewTemperatureReadingPolicy.ValidTemperature(
                        GpuNvapiUsageService.TryReadTemperature()) ??
                        OverviewTemperatureReadingPolicy.ValidTemperature(
                            GpuNvmlUsageService.TryReadTemperature()) ??
                        OverviewTemperatureReadingPolicy.ValidTemperature(
                            CpuTemperatureService.ReadGpuTelemetry().Celsius);
                }
                catch { _referenceSensorGpu = null; }
            }
            // The dispatcher may drop the odd (slow-sensor) sample and keep
            // only the following fast CPU sample. Carry the latest slow
            // generation with BOTH UI frames until actually painted.
            long gpuSensorGeneration = System.Threading.Volatile.Read(ref _latestGpuSensorGeneration);
            long diskSensorGeneration = System.Threading.Volatile.Read(ref _latestDiskSensorGeneration);
            // GPU/disk locals above are reused across worker iterations. Capture
            // the matching values per queued UI frame, not a mutable future
            // reading whose generation might belong to another frame.
            double? sampledGpu = gpu;
            double? sampledDisk = disk;
            bool refreshFastGauges = true;
            bool refreshOverviewChart = tick % 2 == 0;
            tick++;
        return (gpu, disk, tick, sampleStartedTicks, sampleUtc, cpu, ram, networkRates, ramSample, sampledGpu, sampledDisk, refreshFastGauges, refreshOverviewChart, gpuMetricsSample, diskMetricsSample, gpuSensorGeneration, diskSensorGeneration, firstActiveSample);
    }

    private bool LiveMetricsUiPhase(
        CancellationToken token, bool activeOverview, bool gpuMetricsSample, bool diskMetricsSample,
        bool refreshFastGauges, bool refreshOverviewChart, double? sampledGpu, double? sampledDisk,
        long gpuSensorGeneration, long diskSensorGeneration, double? cpu, double? ram,
        (double? Percent, double UsedGb, double TotalGb) ramSample,
        (double DownMbps, double UpMbps, bool Online, bool BaselineReset, string AdapterLabel) networkRates,
        DateTime sampleUtc, long sampleStartedTicks, bool firstActiveSample)
    {
            if (token.IsCancellationRequested) return true;
            if (_windowTelemetryActive && !_liveMetricsDiagnosticSuppressUi &&
                (activeOverview || refreshFastGauges || gpuMetricsSample || diskMetricsSample))
            {
                QueueLiveMetricsUiUpdate(() =>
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
                }, token, sampleStartedTicks);
            }
        return false;
    }
}

