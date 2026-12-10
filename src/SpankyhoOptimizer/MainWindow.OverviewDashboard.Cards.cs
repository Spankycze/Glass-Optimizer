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


}
