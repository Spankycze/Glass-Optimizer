using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunReferenceNetworkSparkReuseBenchmarkPhase()
    {
        const int frames = 360;
        const int sampleMax = 30;
        static (double Ms, long Bytes, int Writes, PointCollection Points)
            Measure(bool reuse)
        {
            var points = new PointCollection();
            int writes = 0;
            long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                // Grow, roll, resize and shrink as on real telemetry/layout.
                int count = frame >= 330 ? 9 : Math.Min(sampleMax, frame + 1);
                double width = frame is >= 120 and < 240 ? 288 : 240;
                if (!reuse) { points.Clear(); writes++; }
                for (int i = 0; i < count; i++)
                {
                    double v = ((i + frame / 3) * 7d) % 43;
                    double x = count == 1 ? width - 2 : 2 + (width - 4) * i / (count - 1d);
                    var next = new Windows.Foundation.Point(x, 31 - v / 43 * 26);
                    if (reuse)
                    {
                        if (SetOverviewChartPoint(points, i, next)) writes++;
                    }
                    else { points.Add(next); writes++; }
                }
                if (reuse)
                {
                    int beforeCount = points.Count;
                    TrimOverviewChartPoints(points, count);
                    writes += beforeCount - points.Count;
                }
            }
            return (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - beforeBytes, writes, points);
        }

        var prior = Measure(false);
        var retained = Measure(true);
        if (prior.Points.Count != 9 || retained.Points.Count != prior.Points.Count)
            throw new InvalidOperationException("Visible network plot size regression.");
        for (int i = 0; i < prior.Points.Count; i++)
            if (prior.Points[i] != retained.Points[i])
                throw new InvalidOperationException("Visible network plot coordinates regressed.");
        if (retained.Writes >= prior.Writes)
            throw new InvalidOperationException("Visible network plot retained-slot updates did not reduce writes.");
        return $"REFERENCE_NETWORK_SPARK_REUSE_BENCH_OK frames={frames} " +
            $"oldWrites={prior.Writes} newWrites={retained.Writes} " +
            $"oldMs={prior.Ms:F3} newMs={retained.Ms:F3} " +
            $"oldAllocatedB={prior.Bytes} newAllocatedB={retained.Bytes} " +
            "geometry=identical resize=true shrink=true";
    }
}

