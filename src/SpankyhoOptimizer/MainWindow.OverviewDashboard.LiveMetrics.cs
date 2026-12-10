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

    private const int LiveMetricsFaultRestarts = 5;

    private async Task RunLiveMetricsSamplingAsync(CancellationToken token)
    {
        int tick = 0;
        double? gpu = null;
        double? disk = null;
        while (!token.IsCancellationRequested)
        {
            var (tick2, gpu2, disk2, activeOverview, idleContinue) = await LiveMetricsIdleGateAsync(tick, gpu, disk, token);
            tick = tick2; gpu = gpu2; disk = disk2;
            if (idleContinue) continue;
            (gpu, disk, tick, var sampleStartedTicks, var sampleUtc, var cpu, var ram, var networkRates, var ramSample, var sampledGpu, var sampledDisk, var refreshFastGauges, var refreshOverviewChart, var gpuMetricsSample, var diskMetricsSample, var gpuSensorGeneration, var diskSensorGeneration, var firstActiveSample) = SampleLiveMetricsTick(tick, gpu, disk);
            if (LiveMetricsUiPhase(token, activeOverview, gpuMetricsSample, diskMetricsSample, refreshFastGauges, refreshOverviewChart, sampledGpu, sampledDisk, gpuSensorGeneration, diskSensorGeneration, cpu, ram, ramSample, networkRates, sampleUtc, sampleStartedTicks, firstActiveSample)) break;

            await Task.Delay(activeOverview ? 2000 : 10000, token).ConfigureAwait(false);
        }
    }


    // At most ONE queued dispatcher callback for Overview telemetry. A busy
    // WinUI thread must show the latest sample rather than replaying every
    // outdated 2-second reading when it becomes responsive again.
    private readonly object _liveMetricsUiGate = new();
    private readonly record struct QueuedLiveMetricsUiSample(
        Action Update, CancellationToken Token, long StartedTicks,
        int NavigationGeneration, int ActivationEpoch);
    private QueuedLiveMetricsUiSample? _latestLiveMetricsUiSample;
    private bool _liveMetricsUiEnqueued;
    private int _liveMetricsActivationEpoch;
    // Monotonic sample generations survive coalescing and worker restarts.
    // Updated only by the sensor worker, acknowledged only on the UI thread.
    private long _latestGpuSensorGeneration;
    private long _latestDiskSensorGeneration;
    private long _paintedGpuSensorGeneration;
    private long _paintedDiskSensorGeneration;


    private static Brush? _overviewNeonBorder;


    private enum OverviewMetricKind { Cpu, Gpu, Ram, Disk }

    private static double? OverviewMetricValue(
        in OverviewPerfSample sample, OverviewMetricKind metric) => metric switch
    {
        OverviewMetricKind.Cpu => sample.Cpu,
        OverviewMetricKind.Gpu => sample.Gpu,
        OverviewMetricKind.Ram => sample.Ram,
        _ => sample.Disk
    };
}
