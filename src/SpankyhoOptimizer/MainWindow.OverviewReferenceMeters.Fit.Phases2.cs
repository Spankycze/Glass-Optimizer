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

    private void RenderReferenceMainPlotPhase(double w, double h)
    {
        if (ReferenceGridNeedsResize(w, h, _referenceGridWidth, _referenceGridHeight))
        {
            for (int i = 0; i < _referencePlotGridLines.Count; i++)
            {
                var l = _referencePlotGridLines[i];
                l.X1 = 0; l.X2 = w;
                l.Y1 = l.Y2 = i * (h - 2) / 4;
            }
            for (int i = 0; i < _referenceVerticalGridLines.Count; i++)
            {
                double x = (i + 1d) * w / 40d;
                _referenceVerticalGridLines[i].StartPoint = new Windows.Foundation.Point(x, 0);
                _referenceVerticalGridLines[i].EndPoint = new Windows.Foundation.Point(x, h);
            }
            _referenceGridWidth = w; _referenceGridHeight = h;
        }

        DateTime rightEdge = DateTime.UtcNow;
        int end = _overviewPerfHistory.Count;
        int first = end;
        DateTime cutoff = rightEdge.AddSeconds(-60);
        while (first > 0 && _overviewPerfHistory[first - 1].Utc >= cutoff) first--;
        first = Math.Max(first, end - 60);
        RenderReferenceCpuHistorySegments(_overviewPerfHistory, first, rightEdge, w, h,
            _referenceRawPlotPoints, _referenceCpuPlot, _referenceCpuGlow, _referenceCpuArea);
        _referenceLastPlotUtc = end == 0 ? default : _overviewPerfHistory[^1].Utc;
    }
}
