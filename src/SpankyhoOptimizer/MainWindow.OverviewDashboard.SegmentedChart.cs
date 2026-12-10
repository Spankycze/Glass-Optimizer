using System;
using System.IO;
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

    private sealed partial class OverviewSegmentedChart
    {
        private readonly bool _fill;
        private const int MaxRetainedFigures = 96;
        private const int MinRetainedFigures = 24;
        private readonly PathGeometry _geometry = new();
        private readonly System.Collections.Generic.List<(PathFigure Figure, PolyLineSegment Line)>
            _pool = new();
        private PolyLineSegment? _current;
        private double _lastX, _lastY, _lastBottom = 78;
        private int _used;
        private int _sparseFrames;
        public Microsoft.UI.Xaml.Shapes.Path Visual { get; }
        public int SegmentCount => _geometry.Figures.Count;
        public PathFigure? GetSegment(int index) =>
            index >= 0 && index < _geometry.Figures.Count ? _geometry.Figures[index] : null;
        public int AllocatedSegments => _pool.Count;

        public OverviewSegmentedChart(Brush? stroke, Brush? fill = null)
        {
            _fill = fill != null;
            Visual = new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = _geometry,
                Stroke = stroke,
                Fill = fill,
                StrokeThickness = stroke != null ? 2.2 : 0,
                StrokeLineJoin = PenLineJoin.Round
            };
        }

        public void Reset()
        {
            // Release native path figures after a burst of transient telemetry
            // failures; bounded pooling avoids retaining hundreds per chart.
            _geometry.Figures.Clear();
            if (_pool.Count > MinRetainedFigures && _used * 4 < _pool.Count)
            {
                if (++_sparseFrames >= 12)
                {
                    int keep = Math.Max(MinRetainedFigures, _used * 2);
                    if (keep < _pool.Count)
                        _pool.RemoveRange(keep, _pool.Count - keep);
                    _sparseFrames = 0;
                }
            }
            else _sparseFrames = 0;
            _current = null;
            _used = 0;
        }


        public void Add(double? percent, double x)
        {
            if (percent is not { } value || !double.IsFinite(value))
            {
                FinishRun();
                return;
            }
            AddPoint(x, 78 - Math.Clamp(value, 0, 100) * .68, 78);
        }

    }
}

