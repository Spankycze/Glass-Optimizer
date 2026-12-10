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
        // The large reference CPU chart uses custom height/time coordinates,
        // but can reuse exactly the same bounded native-figure pool.
        public void AddPoint(double x, double y, double bottom)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                FinishRun();
                return;
            }
            if (_current == null)
            {
                (PathFigure figure, PolyLineSegment line) entry;
                if (_used < _pool.Count) entry = _pool[_used];
                else
                {
                    var line = new PolyLineSegment();
                    var figure = new PathFigure { IsClosed = _fill, IsFilled = _fill };
                    figure.Segments.Add(line);
                    entry = (figure, line);
                    if (_pool.Count < MaxRetainedFigures) _pool.Add(entry);
                }
                _used++;
                entry.line.Points.Clear();
                entry.figure.StartPoint = new Windows.Foundation.Point(x, _fill ? bottom : y);
                _geometry.Figures.Add(entry.figure);
                _current = entry.line;
                if (_fill) _current.Points.Add(new Windows.Foundation.Point(x, y));
            }
            else _current.Points.Add(new Windows.Foundation.Point(x, y));
            _lastX = x;
            _lastY = y;
            _lastBottom = bottom;
        }

        public void FinishRun()
        {
            if (_current == null) return;
            if (_fill)
                _current.Points.Add(new Windows.Foundation.Point(_lastX, _lastBottom));
            else if (_current.Points.Count == 0)
                _current.Points.Add(new Windows.Foundation.Point(_lastX + .4, _lastY));
            _current = null;
        }
    }
}

