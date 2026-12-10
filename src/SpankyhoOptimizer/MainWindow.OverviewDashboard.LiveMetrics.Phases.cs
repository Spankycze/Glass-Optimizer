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
                var (uiPhaseStart, afterGauges) = LiveMetricsGaugesPhase(refreshFastGauges, refreshOverviewChart, cpu, ram, ramSample, sampledGpu, sampledDisk, gpuSensorGeneration, diskSensorGeneration, firstActiveSample);
                LiveMetricsOverviewPhase(activeOverview, cpu, ram, sampledGpu, sampledDisk, sampleUtc, refreshOverviewChart, networkRates, uiPhaseStart, afterGauges);
                }, token, sampleStartedTicks);
            }
        return false;
    }
}

