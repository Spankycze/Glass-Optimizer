using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static int RenderOverviewMetricHistoryPhase(
        System.Collections.Generic.IReadOnlyList<OverviewPerfSample> history,
        int first, DateTime cutoff, DateTime rightEdge,
        OverviewMetricKind metric, OverviewSegmentedChart chart)
    {
        chart.Reset();
        const int columns = 96;
        int bucket = -1, lowIndex = -1, highIndex = -1;
        int lastIndex = -1, emittedIndex = -1;
        double low = 0, high = 0;
        DateTime previousValidUtc = default;
        int rendered = 0;

        void Emit(int index)
        {
            if (index < 0 || index == emittedIndex) return;
            OverviewPerfSample item = history[index];
            chart.Add(OverviewMetricValue(in item, metric),
                OverviewHistoryTimeX(item.Utc, cutoff, rightEdge));
            emittedIndex = index;
            rendered++;
        }

        void Flush(bool includeLast)
        {
            if (lowIndex < 0) return;
            if (lowIndex < highIndex)
            {
                Emit(lowIndex); Emit(highIndex);
            }
            else
            {
                Emit(highIndex); Emit(lowIndex);
            }
            if (includeLast) Emit(lastIndex);
            lowIndex = highIndex = lastIndex = -1;
        }

        for (int i = Math.Max(first, 0); i < history.Count; i++)
        {
            OverviewPerfSample sample = history[i];
            double? metricValue = OverviewMetricValue(in sample, metric);
            bool valid = metricValue is { } v && double.IsFinite(v);
            bool gap = previousValidUtc != default &&
                (sample.Utc <= previousValidUtc ||
                 sample.Utc - previousValidUtc > TimeSpan.FromSeconds(8));
            if (!valid || gap)
            {
                Flush(true);
                chart.FinishRun();
                bucket = -1;
                emittedIndex = -1;
                previousValidUtc = default;
            }
            if (!valid) continue;
            double value = metricValue!.Value;
            double x = OverviewHistoryTimeX(sample.Utc, cutoff, rightEdge);
            int nextBucket = Math.Clamp(
                (int)((x - 38) * columns / 474), 0, columns - 1);
            if (bucket != nextBucket)
            {
                Flush(false);
                bucket = nextBucket;
                lowIndex = highIndex = lastIndex = i;
                low = high = value;
                if (emittedIndex < 0) Emit(i);
            }
            else
            {
                if (value < low) { low = value; lowIndex = i; }
                if (value > high) { high = value; highIndex = i; }
                lastIndex = i;
            }
            previousValidUtc = sample.Utc;
        }
        Flush(true);
        chart.FinishRun();
        return rendered;
    }
}

