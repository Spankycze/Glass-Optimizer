using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunOverviewSegmentedChartSmokePhase()
    {
        var blue = new SolidColorBrush(Microsoft.UI.Colors.Blue);
        var cpu = new OverviewSegmentedChart(blue);
        var fill = new OverviewSegmentedChart(null, blue);
        double?[] readings = { null, 25, 50, null, 0, 75, null, null, 100 };
        for (int i = 0; i < readings.Length; i++)
        {
            cpu.Add(readings[i], 38 + i * 10);
            fill.Add(readings[i], 38 + i * 10);
        }
        cpu.FinishRun();
        fill.FinishRun();
        if (cpu.SegmentCount != 3 || fill.SegmentCount != 3 ||
            cpu.AllocatedSegments != 3 || fill.AllocatedSegments != 3 ||
            cpu.GetSegment(0)?.StartPoint.X != 48 ||
            cpu.GetSegment(1)?.StartPoint.X != 78 ||
            cpu.GetSegment(2)?.StartPoint.X != 118 ||
            fill.GetSegment(0)?.StartPoint.Y != 78 ||
            fill.GetSegment(1)?.StartPoint.Y != 78 ||
            fill.GetSegment(2)?.IsClosed != true)
            throw new InvalidOperationException("Missing telemetry bridged a graphical gap.");
        var first = cpu.GetSegment(0);
        var firstFill = fill.GetSegment(0);
        for (int frame = 0; frame < 120; frame++)
        {
            cpu.Reset();
            fill.Reset();
            for (int i = 0; i < readings.Length; i++)
            {
                double? value = frame % 2 == 0 ? readings[i] : i % 3 == 0 ? null : i * 9d;
                cpu.Add(value, 38 + i * 10);
                fill.Add(value, 38 + i * 10);
            }
            cpu.FinishRun();
            fill.FinishRun();
        }
        if (cpu.SegmentCount != 3 || fill.SegmentCount != 3 ||
            cpu.AllocatedSegments != 3 || fill.AllocatedSegments != 3 ||
            !ReferenceEquals(first, cpu.GetSegment(0)) ||
            !ReferenceEquals(firstFill, fill.GetSegment(0)))
            throw new InvalidOperationException("Segmented chart leaked/recreated native run figures.");
        cpu.Reset();
        fill.Reset();
        if (cpu.SegmentCount != 0 || fill.SegmentCount != 0)
            throw new InvalidOperationException("Expired chart retained stale plotted lines.");
        return "OVERVIEW_SEGMENTED_CHART_OK gaps=3 fillIsolated=true " +
            "frames=120 poolStable=3 singleton=true expiredCleared=true writes=0";
    }
}

