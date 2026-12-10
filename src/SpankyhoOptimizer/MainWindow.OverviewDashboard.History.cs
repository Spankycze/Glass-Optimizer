using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static double OverviewHistoryTimeX(
        DateTime sampleUtc, DateTime cutoff, DateTime rightEdge)
    {
        double duration = (rightEdge - cutoff).TotalSeconds;
        if (duration <= 0) return 512;
        return 38 + 474 * Math.Clamp(
            (sampleUtc - cutoff).TotalSeconds / duration, 0, 1);
    }

    // A per-metric 96-column envelope retains real short peaks and minima,
    // unlike taking every Nth history sample. Missing native counters and
    // >8s pauses terminate independent native path figures. At steady load
    // there are at most two extrema/column (~192 points/metric) rather than
    // rebuilding thousands of native points on each 4-second UI refresh.
    private static int RenderOverviewMetricHistory(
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

    // Reusable per-metric cursor. Unlike the legacy five-pass traversal,
    // sample time, x and bucket are computed ONCE per history item.
    // RAM fill shares RAM's extrema instead of rescanning all samples.
    private sealed class OverviewEnvelopeCursor
    {
        private System.Collections.Generic.IReadOnlyList<OverviewPerfSample>? _history;
        private OverviewSegmentedChart? _line;
        private OverviewSegmentedChart? _fill;
        private OverviewMetricKind _metric;
        private DateTime _cutoff, _rightEdge, _previousValidUtc;
        private int _bucket, _lowIndex, _highIndex, _lastIndex, _emittedIndex;
        private double _low, _high;

        public void Begin(
            System.Collections.Generic.IReadOnlyList<OverviewPerfSample> history,
            DateTime cutoff, DateTime rightEdge, OverviewMetricKind metric,
            OverviewSegmentedChart line, OverviewSegmentedChart? fill = null)
        {
            _history = history;
            _metric = metric;
            _line = line;
            _fill = fill;
            _cutoff = cutoff;
            _rightEdge = rightEdge;
            _previousValidUtc = default;
            _bucket = _lowIndex = _highIndex = _lastIndex = _emittedIndex = -1;
            _low = _high = 0;
            line.Reset();
            fill?.Reset();
        }

        private void Emit(int index)
        {
            if (index < 0 || index == _emittedIndex || _history == null)
                return;
            OverviewPerfSample item = _history[index];
            double x = OverviewHistoryTimeX(item.Utc, _cutoff, _rightEdge);
            double? value = OverviewMetricValue(in item, _metric);
            _line?.Add(value, x);
            _fill?.Add(value, x);
            _emittedIndex = index;
        }

        private void Flush(bool includeLast)
        {
            if (_lowIndex < 0) return;
            if (_lowIndex < _highIndex)
            {
                Emit(_lowIndex); Emit(_highIndex);
            }
            else
            {
                Emit(_highIndex); Emit(_lowIndex);
            }
            if (includeLast) Emit(_lastIndex);
            _lowIndex = _highIndex = _lastIndex = -1;
        }

        public void Push(int index, in OverviewPerfSample sample,
            int nextBucket)
        {
            double? metricValue = OverviewMetricValue(in sample, _metric);
            bool valid = metricValue is { } v && double.IsFinite(v);
            bool gap = _previousValidUtc != default &&
                (sample.Utc <= _previousValidUtc ||
                 sample.Utc - _previousValidUtc > TimeSpan.FromSeconds(8));
            if (!valid || gap)
            {
                Flush(true);
                _line?.FinishRun();
                _fill?.FinishRun();
                _bucket = -1;
                _emittedIndex = -1;
                _previousValidUtc = default;
            }
            if (!valid) return;

            double value = metricValue!.Value;
            if (_bucket != nextBucket)
            {
                Flush(false);
                _bucket = nextBucket;
                _lowIndex = _highIndex = _lastIndex = index;
                _low = _high = value;
                if (_emittedIndex < 0) Emit(index);
            }
            else
            {
                if (value < _low) { _low = value; _lowIndex = index; }
                if (value > _high) { _high = value; _highIndex = index; }
                _lastIndex = index;
            }
            _previousValidUtc = sample.Utc;
        }

        public void End()
        {
            Flush(true);
            _line?.FinishRun();
            _fill?.FinishRun();
            // Do not retain a navigated-away UI tree through long-lived cursors.
            _line = null;
            _fill = null;
            _history = null;
        }
    }

    private readonly OverviewEnvelopeCursor[] _overviewEnvelopeCursors =
    {
        new(), new(), new(), new()
    };

    // One chronological history traversal for four series + RAM area.
    // Cursor state is pooled for the life of MainWindow; no per-refresh
    // LINQ enumerators, delegate captures, arrays or native figure churn.
    private static void RenderOverviewHistoryBatch(
        System.Collections.Generic.IReadOnlyList<OverviewPerfSample> history,
        int first, DateTime cutoff, DateTime rightEdge,
        OverviewEnvelopeCursor[] cursors,
        OverviewSegmentedChart cpu, OverviewSegmentedChart gpu,
        OverviewSegmentedChart ram, OverviewSegmentedChart disk,
        OverviewSegmentedChart ramFill)
    {
        const int columns = 96;
        cursors[0].Begin(history, cutoff, rightEdge, OverviewMetricKind.Cpu, cpu);
        cursors[1].Begin(history, cutoff, rightEdge, OverviewMetricKind.Gpu, gpu);
        cursors[2].Begin(history, cutoff, rightEdge, OverviewMetricKind.Ram, ram, ramFill);
        cursors[3].Begin(history, cutoff, rightEdge, OverviewMetricKind.Disk, disk);
        try
        {
            for (int i = Math.Max(first, 0); i < history.Count; i++)
            {
                OverviewPerfSample sample = history[i];
                double x = OverviewHistoryTimeX(sample.Utc, cutoff, rightEdge);
                int bucket = Math.Clamp(
                    (int)((x - 38) * columns / 474), 0, columns - 1);
                cursors[0].Push(i, in sample, bucket);
                cursors[1].Push(i, in sample, bucket);
                cursors[2].Push(i, in sample, bucket);
                cursors[3].Push(i, in sample, bucket);
            }
        }
        finally
        {
            for (int i = 0; i < cursors.Length; i++)
                cursors[i].End();
        }
    }


    // Read-only synthetic native-memory edge cases, detached WinUI data.
    // Never allocates physical RAM, changes Windows settings or forces GC.
}
