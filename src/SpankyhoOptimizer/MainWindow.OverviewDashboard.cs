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

    private sealed class OverviewTextRefs
    {
        public required TextBlock Cpu { get; init; }
        public required TextBlock Gpu { get; init; }
        public required TextBlock Ram { get; init; }
        public required TextBlock Disk { get; init; }
        public required TextBlock Os { get; init; }
        public required TextBlock Board { get; init; }
        public required TextBlock Power { get; init; }
        public required TextBlock Network { get; init; }
        public required TextBlock Driver { get; init; }
        public required TextBlock History { get; init; }
        public required TextBlock Windows { get; init; }
        // Data completion can precede creation of the deferred status card.
        public string SystemStatus { get; set; } = OverviewSystemLoading;
        public string DriverStatus { get; set; } = OverviewDriverLoading;
    }

    private System.Collections.Generic.List<UIElement>? _overviewPageCache;
    private OverviewTextRefs? _overviewTextRefs;
    private Grid? _overviewGaugeHost;
    private Grid? _overviewGaugeQueuedHost;
    private CancellationToken _overviewGaugeQueuedToken;
    private Border? _overviewGaugePanel;
    private Grid? _overviewTelemetryGrid;
    private Grid? _overviewMetricsHost;
    private Grid? _overviewLiveHost;
    private Grid? _overviewCardsQueuedHost;
    private CancellationToken _overviewCardsQueuedToken;
    private bool _overviewCacheCompact;
    private DateTime _overviewPageCacheUsedAt;

    private CancellationTokenSource? _liveMetricsCts;
    private Image? _titleBarLogoImage;
    private GaugeRefs? _cpuGauge;
    private GaugeRefs? _ramGauge;
    private GaugeRefs? _gpuGauge;
    private GaugeRefs? _diskGauge;

    private readonly record struct OverviewPerfSample(DateTime Utc, double? Cpu, double? Gpu, double? Ram, double? Disk);
    private readonly System.Collections.Generic.List<OverviewPerfSample> _overviewPerfHistory = new(2048);
    private DateTime _overviewNextHistoryPruneUtc = DateTime.MinValue;
    private DateTime _overviewChartLastRenderedSampleUtc;
    private DateTime _overviewChartLastRenderedRightEdgeUtc;
    private int _overviewChartLastRenderedRangeMinutes;
    private int _overviewChartLastRenderedFirst = -1;
    private int _overviewChartLastRenderedSourceCount = -1;
    private OverviewSegmentedChart? _overviewCpuChartLine;
    private OverviewSegmentedChart? _overviewGpuChartLine;
    private OverviewSegmentedChart? _overviewRamChartLine;
    private OverviewSegmentedChart? _overviewDiskChartLine;
    private OverviewSegmentedChart? _overviewRamChartFill;

    // A PathFigure per contiguous VALID sensor run. Reuse the WinUI figures and
    // native point collections across renders, so missing readings never draw
    // a misleading line/fill between two distant measurements.
    private sealed class OverviewSegmentedChart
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
    private int _overviewRangeMinutes = 1;

    private TextBlock? _overviewCpuFooterText;
    private TextBlock? _overviewGpuFooterText;
    private TextBlock? _overviewRamFooterText;
    private TextBlock? _overviewDiskFooterText;
    private Border? _overviewCpuFooterFill;
    private Border? _overviewGpuFooterFill;
    private Border? _overviewRamFooterFill;
    private Border? _overviewDiskFooterFill;
    private TextBlock? _overviewUptimeText;
    // A complete native-target/value key also handles an Overview card rebuild
    // with numerically unchanged sensors; skip text formatting only, never plots.
    private readonly record struct OverviewFooterTextKey(
        TextBlock? CpuText, TextBlock? GpuText, TextBlock? RamText, TextBlock? DiskText,
        double? Cpu, double? Gpu, double? Ram, double? Disk);
    private OverviewFooterTextKey? _overviewLastFooterTextKey;
    private TextBlock? _overviewLastUptimeTextTarget;
    private long _overviewLastUptimeMinute = -1;
    private TextBlock? _overviewNetworkStatusText;
    private TextBlock? _overviewNetworkSpeedText;
    // Preserve the existing chart cadence but avoid rebuilding two labels on
    // steady 2-second readings. Include the native targets in the key so a
    // rebuilt/reattached strip receives its current values on the first tick.
    private readonly record struct OverviewNetworkStripKey(
        TextBlock? Status, TextBlock? Speed, double Down, double Up, bool Online);
    private OverviewNetworkStripKey? _overviewLastNetworkStripKey;
    private Polyline? _overviewNetDownLine;
    private Polyline? _overviewNetUpLine;
    private readonly System.Collections.Generic.Queue<double> _overviewNetDownSamples = new();
    private readonly System.Collections.Generic.Queue<double> _overviewNetUpSamples = new();
    private System.Net.NetworkInformation.NetworkInterface[]? _overviewNetInterfaces;
    private DateTime _overviewNetInterfaceRefreshUtc;
    private string _overviewNetInterfaceIdentity = string.Empty;
    // Only successfully read NICs contribute to totals. Track that membership
    // separately from the 10-second Up-NIC discovery, with no per-tick array.
    private string[]? _overviewMeasuredNicIds;
    private readonly System.Collections.Generic.List<string> _overviewSampleNicIds = new(4);
    private DateTime _overviewNextNetworkChartUtc = DateTime.MinValue;
    // Retain the most recent genuinely flat chart geometry without native writes.
    // The next changed sample, resize or reset uses a single Clear/Add batch.
    private bool _overviewNetworkWasFlat;
    private double _overviewNetworkFlatWidth = double.NaN;
    private double _overviewNetworkFlatDown = double.NaN;
    private double _overviewNetworkFlatUp = double.NaN;
    private long _overviewPrevRxBytes;
    private long _overviewPrevTxBytes;
    private DateTime _overviewPrevNetUtc;

    private TextBlock? _overviewChangelogCaption;
    private TextBlock[]? _overviewHistoryTimes;
    private TextBlock[]? _overviewHistoryRows;
    private TextBlock? _overviewSystemStatusText;
    private TextBlock? _overviewDriverStatusText;
    private TextBlock? _overviewHardwareCpuText;
    private TextBlock? _overviewHardwareGpuText;
    private TextBlock? _overviewHardwareRamText;
    private TextBlock? _overviewHardwareDiskText;
    private string? _overviewActiveTweaksLogSignature;
    private DateTime _overviewActiveTweaksLastLogUtc;


    private long _lastCpuIdle;
    private long _lastCpuKernel;
    private long _lastCpuUser;
    private bool _customTitleBarPrimed;
    private bool _titleContentBuiltSynchronously;


}
