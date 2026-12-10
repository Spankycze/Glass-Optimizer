using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // A rare driver/PDH failure can alternate valid/missing readings for
    // hours. PathFigures beyond the bounded cache stay visible THIS frame
    // but are never retained in the pool afterward. Once the sensor recovers,
    // shrink old cached native figures after a grace interval.
    internal static string RunOverviewNativeFigureRetentionSmoke()
    {
        var chart = new OverviewSegmentedChart(
            new SolidColorBrush(Microsoft.UI.Colors.Blue));
        const int values = 600;
        for (int frame = 0; frame < 3; frame++)
        {
            chart.Reset();
            for (int i = 0; i < values; i++)
                chart.Add(i % 2 == 0 ? i % 100 : null, 38 + i * .1);
            chart.FinishRun();
            if (chart.SegmentCount != values / 2 ||
                chart.AllocatedSegments != 96 ||
                chart.GetSegment(values / 2 - 1) == null)
                throw new InvalidOperationException(
                    "Overview prolonged native sensor failure retained unbounded figures.");
        }
        for (int frame = 0; frame < 16; frame++)
        {
            chart.Reset();
            chart.Add(40, 38);
            chart.Add(41, 48);
            chart.FinishRun();
            if (chart.SegmentCount != 1 ||
                chart.GetSegment(0)?.StartPoint.X != 38)
                throw new InvalidOperationException("Overview figure pool shrank a live line.");
        }
        if (chart.AllocatedSegments != 24)
            throw new InvalidOperationException(
                $"Overview recovered native figure pool did not shrink: {chart.AllocatedSegments}.");
        chart.Reset();
        if (chart.SegmentCount != 0)
            throw new InvalidOperationException("Overview stale figures survived history reset.");
        return "OVERVIEW_NATIVE_FIGURE_RETENTION_OK stormRuns=300 " +
            "retainedMax=96 recoveredRetained=24 sparseFrames=16 " +
            "livePathPreserved=true emptyCleared=true writes=0";
    }

    internal static string RunOverviewSegmentedChartSmoke()
    {
        return RunOverviewSegmentedChartSmokePhase();
    }

    private static bool AppendOverviewOptionalMetricPoint(
        PointCollection points, double? percent, double x)
    {
        if (percent is not { } value || !double.IsFinite(value))
            return false;
        points.Add(new Windows.Foundation.Point(
            x, 78 - Math.Clamp(value, 0, 100) * .68));
        return true;
    }

    // Verifies that missing native samples remain missing through history and
    // actual detached WinUI chart points. No hardware probes or OS writes.
    internal static string RunOverviewOptionalTelemetrySmoke()
    {
        var cpu = new PointCollection();
        var gpu = new PointCollection();
        var disk = new PointCollection();
        DateTime now = new(2026, 10, 12, 20, 0, 0, DateTimeKind.Utc);
        var unavailable = new OverviewPerfSample(now, null, null, 50, null);
        var idle = new OverviewPerfSample(now.AddSeconds(2), 0, 0, 50, 0);
        var loaded = new OverviewPerfSample(now.AddSeconds(4), 50, 75, 50, 40);
        if (AppendOverviewOptionalMetricPoint(cpu, unavailable.Cpu, 38) ||
            AppendOverviewOptionalMetricPoint(gpu, unavailable.Gpu, 38) ||
            AppendOverviewOptionalMetricPoint(disk, unavailable.Disk, 38) ||
            cpu.Count != 0 || gpu.Count != 0 || disk.Count != 0 ||
            !AppendOverviewOptionalMetricPoint(cpu, idle.Cpu, 138) ||
            !AppendOverviewOptionalMetricPoint(gpu, idle.Gpu, 138) ||
            !AppendOverviewOptionalMetricPoint(disk, idle.Disk, 138) ||
            !AppendOverviewOptionalMetricPoint(cpu, loaded.Cpu, 238) ||
            !AppendOverviewOptionalMetricPoint(gpu, loaded.Gpu, 238) ||
            !AppendOverviewOptionalMetricPoint(disk, loaded.Disk, 238) ||
            cpu.Count != 2 || gpu.Count != 2 || disk.Count != 2 ||
            Math.Abs(cpu[0].Y - 78) > .001 ||
            Math.Abs(gpu[1].Y - 27) > .001 ||
            Math.Abs(disk[1].Y - 50.8) > .001 ||
            AppendOverviewOptionalMetricPoint(gpu, double.NaN, 338) ||
            AppendOverviewOptionalMetricPoint(disk, double.PositiveInfinity, 338) ||
            gpu.Count != 2 || disk.Count != 2)
            throw new InvalidOperationException(
                "Overview missing telemetry rendered as a false 0% graph dip.");

        // In kernel32 GetSystemTimes, kernelDelta includes idleDelta.
        if (ComputeOverviewCpuPercent(500, 750, 250) != 50 ||
            ComputeOverviewCpuPercent(0, 500, 500) != 100 ||
            ComputeOverviewCpuPercent(1000, 1000, 0) != 0 ||
            ComputeOverviewCpuPercent(1100, 1000, 0) != null ||
            ComputeOverviewCpuPercent(-1, 500, 500) != null ||
            ComputeOverviewCpuPercent(100, -1, 500) != null ||
            ComputeOverviewCpuPercent(100, 500, -1) != null ||
            ComputeOverviewCpuPercent(0, 0, 0) != null ||
            ComputeOverviewCpuPercent(0, long.MaxValue, 1) != null)
            throw new InvalidOperationException("CPU idle/native counter validity regression.");
        return "OVERVIEW_OPTIONAL_TELEMETRY_OK missingCpuGpuDisk=true " +
            "trueIdleZero=true recovery=true invalidFinite=true " +
            "counterRollback=true counterOverflow=true writes=0";
    }
}
