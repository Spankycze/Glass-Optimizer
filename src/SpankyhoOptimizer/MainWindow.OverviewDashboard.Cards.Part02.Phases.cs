using System;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static string RunOverviewNetworkPointReuseBenchmarkPhase()
    {
        const int frames = 360;
        const int maxPoints = 14;
        static (double Ms, long Bytes, int Writes, PointCollection Down, PointCollection Up)
            Sample(bool reuse)
        {
            var down = new PointCollection();
            var up = new PointCollection();
            int writes = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                // Include an unchanged segment, rolling data, then a shorter
                // collection to exercise retained geometry and stale trimming.
                int count = frame >= 320 ? 5 : Math.Min(maxPoints, 1 + frame);
                if (!reuse)
                {
                    down.Clear();
                    up.Clear();
                    writes += 2;
                }
                for (int i = 0; i < count; i++)
                {
                    double x = count == 1 ? 502 : 2 + i * 500d / (count - 1);
                    double yDown = 44 - ((i + (frame / 4)) % 13) * 1.4;
                    double yUp = 46 - ((i * 2 + (frame / 4)) % 13) * 1.2;
                    var nextDown = new Windows.Foundation.Point(x, yDown);
                    var nextUp = new Windows.Foundation.Point(x, yUp);
                    if (reuse)
                    {
                        if (SetOverviewChartPoint(down, i, nextDown)) writes++;
                        if (SetOverviewChartPoint(up, i, nextUp)) writes++;
                    }
                    else
                    {
                        down.Add(nextDown);
                        up.Add(nextUp);
                        writes += 2;
                    }
                }
                if (reuse)
                {
                    int oldDown = down.Count, oldUp = up.Count;
                    TrimOverviewChartPoints(down, count);
                    TrimOverviewChartPoints(up, count);
                    writes += oldDown - down.Count + oldUp - up.Count;
                }
            }
            return (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before, writes, down, up);
        }
        var baseline = Sample(false);
        var optimized = Sample(true);
        if (baseline.Down.Count != optimized.Down.Count ||
            baseline.Up.Count != optimized.Up.Count ||
            baseline.Down.Count != 5 || baseline.Up.Count != 5)
            throw new InvalidOperationException("Network chart point count regression.");
        for (int i = 0; i < baseline.Down.Count; i++)
        {
            if (baseline.Down[i] != optimized.Down[i] ||
                baseline.Up[i] != optimized.Up[i])
                throw new InvalidOperationException("Network chart geometry regression.");
        }
        if (optimized.Writes >= baseline.Writes)
            throw new InvalidOperationException("Network chart reuse did not reduce collection writes.");
        return $"OVERVIEW_NETWORK_POINT_REUSE_BENCH_OK frames={frames} " +
            $"baselineWrites={baseline.Writes} reuseWrites={optimized.Writes} " +
            $"baselineMs={baseline.Ms:F3} reuseMs={optimized.Ms:F3} " +
            $"baselineAllocatedB={baseline.Bytes} reuseAllocatedB={optimized.Bytes} " +
            "geometry=identical shrink=true";
    }
}

