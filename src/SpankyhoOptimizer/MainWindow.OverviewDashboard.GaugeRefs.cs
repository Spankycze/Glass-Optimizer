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

    private sealed class GaugeRefs
    {
        public required TextBlock ValueText { get; init; }
        public required TextBlock SecondaryText { get; init; }
        public required TextBlock MinText { get; init; }
        public required TextBlock AvgText { get; init; }
        public required TextBlock PeakText { get; init; }
        public required TextBlock StatusText { get; init; }
        public required Border StatusBadge { get; init; }
        public required Polyline Sparkline { get; init; }
        public required Ellipse EndDot { get; init; }
        public required Canvas SparkHost { get; init; }
        public RowDefinition? ReferenceSparkRow { get; init; }
        public required Border Fill { get; init; }
        public required FrameworkElement TrackHost { get; init; }
        public bool VerticalLevel { get; init; }
        public bool LocalSparkScale { get; init; }
        public FrameworkElement? ReactiveElement { get; init; }
        // The fill only needs rebuilding when the underlying sparkline changes.
        public Action<double, bool>? VisualUpdater { get; init; }
        // Reference cards use segmented bars; their legacy Fill is detached.
        public bool SegmentedLevel { get; init; }
        // Clear visible segments/trend on transition to unavailable telemetry.
        public Action? ResetVisibleState { get; init; }
        public Polygon? SparkFill { get; init; }
        public int SparklineRedrawCount { get; set; }
        public System.Collections.Generic.Queue<double> Samples { get; } = new();
        public double CurrentValue { get; set; }
        public int MissingSamples { get; set; }
        // Avoid changing WinUI brushes and re-uploading identical sparkline
        // geometry every 2–4 seconds while values and layout are steady.
        public int LastAppearance { get; set; } = -1;
        public double LastSparkValue { get; set; } = double.NaN;
        public int ConsecutiveSameSamples { get; set; }
        public double LastSparkWidth { get; set; } = double.NaN;
        public double LastSparkHeight { get; set; } = double.NaN;
        public double LastValueLabel { get; set; } = double.NaN;
        public double LastMinLabel { get; set; } = double.NaN;
        public double LastAvgLabel { get; set; } = double.NaN;
        public double LastPeakLabel { get; set; } = double.NaN;
    }
}

