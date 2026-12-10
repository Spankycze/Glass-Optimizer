using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private sealed partial class OverviewEnvelopeCursor
    {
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
}

