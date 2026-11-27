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
    private static double? OverviewFiniteFooterValue(double? value) =>
        value is { } v && double.IsFinite(v) ? Math.Clamp(v, 0d, 100d) : null;

    private void UpdateOverviewFooterReadouts(double? cpu, double? gpu, double? ram, double? disk)
    {
        cpu = OverviewFiniteFooterValue(cpu);
        gpu = OverviewFiniteFooterValue(gpu);
        ram = OverviewFiniteFooterValue(ram);
        disk = OverviewFiniteFooterValue(disk);
        if (_overviewCpuFooterText != null || _overviewGpuFooterText != null ||
            _overviewRamFooterText != null || _overviewDiskFooterText != null)
        {
            var key = new OverviewFooterTextKey(
                _overviewCpuFooterText, _overviewGpuFooterText,
                _overviewRamFooterText, _overviewDiskFooterText,
                cpu, gpu, ram, disk);
            if (_overviewLastFooterTextKey != key)
            {
                if (_overviewCpuFooterText != null)
                    SetOverviewTextIfChanged(_overviewCpuFooterText,
                        cpu is { } c ? $"{c:0}% využití" : "Telemetrie CPU čeká…");
                if (_overviewGpuFooterText != null)
                    SetOverviewTextIfChanged(_overviewGpuFooterText,
                        gpu is { } g ? $"{g:0}% využití" : "Telemetrie GPU čeká…");
                if (_overviewRamFooterText != null)
                    SetOverviewTextIfChanged(_overviewRamFooterText,
                        ram is { } r ? $"{r:0}% využití" : "Telemetrie RAM čeká…");
                if (_overviewDiskFooterText != null)
                    SetOverviewTextIfChanged(_overviewDiskFooterText,
                        disk is { } d ? $"{d:0}% aktivita" : "Telemetrie disku čeká…");
                _overviewLastFooterTextKey = key;
            }
        }
        if (_overviewCpuFooterFill != null)
            SetOverviewWidthIfChanged(_overviewCpuFooterFill, 48 * (cpu ?? 0) / 100d);
        if (_overviewGpuFooterFill != null)
            SetOverviewWidthIfChanged(_overviewGpuFooterFill, 48 * (gpu ?? 0) / 100d);
        if (_overviewRamFooterFill != null)
            SetOverviewWidthIfChanged(_overviewRamFooterFill, 48 * (ram ?? 0) / 100d);
        if (_overviewDiskFooterFill != null)
            SetOverviewWidthIfChanged(_overviewDiskFooterFill, 48 * (disk ?? 0) / 100d);
    }

    private void UpdateOverviewUptimeReadout()
    {
        if (_overviewUptimeText == null) return;
        // The visible uptime has MINUTE precision. No new timer is required;
        // keep the same 2-second UI tick and refresh on minute/card changes.
        long minute = Environment.TickCount64 / 60000;
        if (_overviewLastUptimeMinute != minute ||
            !ReferenceEquals(_overviewLastUptimeTextTarget, _overviewUptimeText))
        {
            SetOverviewTextIfChanged(_overviewUptimeText, FormatUptime());
            _overviewLastUptimeMinute = minute;
            _overviewLastUptimeTextTarget = _overviewUptimeText;
        }
    }

    private static void ClearOverviewNetworkPlot(PointCollection? points)
    {
        if (points != null)
            TrimOverviewChartPoints(points, 0);
    }

    private void UpdateOverviewNetworkVisuals(double downMbps, double upMbps, bool online)
    {
        if (_overviewNetworkStatusText != null || _overviewNetworkSpeedText != null)
        {
            var key = new OverviewNetworkStripKey(_overviewNetworkStatusText,
                _overviewNetworkSpeedText, downMbps, upMbps, online);
            if (_overviewLastNetworkStripKey != key)
            {
                if (_overviewNetworkStatusText != null)
                    SetOverviewTextIfChanged(_overviewNetworkStatusText,
                        online ? "Aktivní připojení" : "Síť odpojena");
                if (_overviewNetworkSpeedText != null)
                    SetOverviewTextIfChanged(_overviewNetworkSpeedText,
                        $"↓ {FormatRate(downMbps)}      ↑ {FormatRate(upMbps)}");
                _overviewLastNetworkStripKey = key;
            }
        }

        DateTime now = DateTime.UtcNow;
        if (now < _overviewNextNetworkChartUtc) return;
        _overviewNextNetworkChartUtc = now.AddSeconds(4);

        _overviewNetDownSamples.Enqueue(downMbps);
        _overviewNetUpSamples.Enqueue(upMbps);
        while (_overviewNetDownSamples.Count > 14) _overviewNetDownSamples.Dequeue();
        while (_overviewNetUpSamples.Count > 14) _overviewNetUpSamples.Dequeue();

        if (_overviewNetDownLine?.Parent is Canvas chart) RenderOverviewNetworkChart(chart);
    }

    private void RenderOverviewNetworkChart(Canvas chart)
    {
        if (_overviewNetDownLine == null || _overviewNetUpLine == null) return;
        double width = chart.ActualWidth;
        if (!double.IsFinite(width) || width <= 4) return;
        double max = 1, lastDown = double.NaN, lastUp = double.NaN;
        bool flatDown = true, flatUp = true;
        foreach (double value in _overviewNetDownSamples)
        {
            max = Math.Max(max, value);
            if (!double.IsNaN(lastDown) && lastDown != value) flatDown = false;
            lastDown = value;
        }
        foreach (double value in _overviewNetUpSamples)
        {
            max = Math.Max(max, value);
            if (!double.IsNaN(lastUp) && lastUp != value) flatUp = false;
            lastUp = value;
        }

        int count = Math.Min(_overviewNetDownSamples.Count, _overviewNetUpSamples.Count);
        if (count <= 0)
        {
            _overviewNetworkWasFlat = false;
            TrimOverviewChartPoints(_overviewNetDownLine.Points, 0);
            TrimOverviewChartPoints(_overviewNetUpLine.Points, 0);
            return;
        }

        // Native reads followed by per-point setters are substantially more
        // expensive under rolling data than one Clear/Add batch. The flat
        // path avoids ALL native changes once the same full geometry was drawn.
        bool flat = flatDown && flatUp;
        if (flat && _overviewNetworkWasFlat &&
            _overviewNetworkFlatWidth == width &&
            _overviewNetworkFlatDown == lastDown &&
            _overviewNetworkFlatUp == lastUp &&
            _overviewNetDownLine.Points.Count == count &&
            _overviewNetUpLine.Points.Count == count)
            return;

        var downPoints = _overviewNetDownLine.Points;
        var upPoints = _overviewNetUpLine.Points;
        downPoints.Clear();
        upPoints.Clear();
        double plotWidth = width - 4;
        double xStep = count <= 1 ? 0 : plotWidth / (count - 1);
        using var downEnumerator = _overviewNetDownSamples.GetEnumerator();
        using var upEnumerator = _overviewNetUpSamples.GetEnumerator();
        for (int i = 0; i < count && downEnumerator.MoveNext() && upEnumerator.MoveNext(); i++)
        {
            double x = count <= 1 ? width - 2 : 2 + i * xStep;
            double downY = 44 - Math.Clamp(downEnumerator.Current / max, 0, 1) * 28;
            double upY = 46 - Math.Clamp(upEnumerator.Current / max, 0, 1) * 28;
            downPoints.Add(new Windows.Foundation.Point(x, downY));
            upPoints.Add(new Windows.Foundation.Point(x, upY));
        }
        _overviewNetworkWasFlat = flat;
        _overviewNetworkFlatWidth = width;
        _overviewNetworkFlatDown = lastDown;
        _overviewNetworkFlatUp = lastUp;
    }

    // Detached native WinUI collections: compare old Clear/Add with point-slot
    // reuse, assert identical geometry after steady, rolling, and shrinking
    // samples. This is not a claim about visible FPS.
    internal static string RunOverviewNetworkPointReuseBenchmark()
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

    private Border BuildOverviewOptimizerStatusCard(TextBlock activeTweaks, TextBlock uptime)
    {
        activeTweaks.FontSize = 10.75;
        activeTweaks.FontWeight = FontWeights.SemiBold;
        activeTweaks.Foreground = TextPrimaryBrush();
        activeTweaks.TextWrapping = TextWrapping.Wrap;
        activeTweaks.MaxLines = 3;

        uptime.FontSize = 12;
        uptime.FontWeight = FontWeights.SemiBold;
        uptime.Foreground = TextPrimaryBrush();

        var root = new StackPanel { Spacing = 9 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(OverviewGlowIcon("system", 21, RamMetricBrush()));
        head.Children.Add(new TextBlock
        {
            Text = "Stav optimizeru",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush()
        });
        root.Children.Add(head);

        var tweakBox = new Border
        {
            Background = OverviewLiquidInset(),
            BorderBrush = OverviewLiquidEdge(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 8, 10, 8),
            Child = activeTweaks
        };
        root.Children.Add(tweakBox);

        _overviewSystemStatusText = new TextBlock
        {
            Text = _overviewTextRefs?.SystemStatus ?? OverviewSystemLoading,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            FontSize = 10.5,
            Foreground = RamMetricBrush()
        };
        _overviewDriverStatusText = new TextBlock
        {
            Text = _overviewTextRefs?.DriverStatus ?? OverviewDriverLoading,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush()
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_overviewSystemStatusText, "OverviewSystemLoadStatus");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_overviewDriverStatusText, "OverviewDriverLoadStatus");
        root.Children.Add(_overviewSystemStatusText);
        root.Children.Add(_overviewDriverStatusText);

        var uptimeRow = new Grid { ColumnSpacing = 8 };
        uptimeRow.ColumnDefinitions.Add(new ColumnDefinition());
        uptimeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        uptimeRow.Children.Add(new TextBlock
        {
            Text = "Uptime",
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(uptime, 1);
        uptimeRow.Children.Add(uptime);
        root.Children.Add(uptimeRow);

        var card = BlackCard(root, 190);
        card.Tag = "OverviewOptimizerStatus";
        return card;
    }

    private static string FormatUptime()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (uptime.TotalDays >= 1) return $"{(int)uptime.TotalDays} d {uptime.Hours} h {uptime.Minutes} min";
        return $"{uptime.Hours} h {uptime.Minutes} min";
    }
}
