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

    private void UpdateReferenceHeaderPhase(double? cpu,double? ram,double?gpu,double?disk,
        bool refreshPlot = true)
    {
        if (_referenceChartCpu == null) return;
        // Native TextBlock setters already skip equal text, but formatting all
        // 4 rates plus clock and GPU temperature every 2 seconds still allocates
        // managed strings. Cache the exact *inputs* so a new value with the same
        // rounded label is still handled by the existing display policy.
        double? safeCpu = cpu is { } c && double.IsFinite(c)
            ? ReferenceFiniteCpuPercent(c) : null;
        double? safeRam = ram is { } m && double.IsFinite(m) ? m : null;
        double? safeGpu = gpu is { } g && double.IsFinite(g) ? g : null;
        double? safeDisk = disk is { } d && double.IsFinite(d) ? d : null;
        double? clock = _cpuGauge != null && _referenceCpuClockMhz is { } mhz &&
            double.IsFinite(mhz) && mhz > 100 ? mhz : null;
        double? gpuTemperature = _gpuGauge != null && _referenceSensorGpu is { } t &&
            double.IsFinite(t) && _overviewTextRefs != null ? t : null;
        string? gpuLabel = gpuTemperature.HasValue ? _overviewTextRefs!.Gpu.Text : null;
        var next = new ReferenceHeaderTextKey(
            safeCpu, safeRam, safeGpu, safeDisk, clock, gpuTemperature, gpuLabel);
        var previous = _referenceLastHeaderTextKey;
        if (previous != next)
        {
            if (!previous.HasValue || previous.Value.Cpu != next.Cpu)
            {
                string label = next.Cpu is { } value ? $"{value:0} %" : "—";
                SetOverviewTextIfChanged(_referenceChartCpu, label);
                SetOverviewTextIfChanged(_referenceLeftUsage!, label);
            }
            if (!previous.HasValue || previous.Value.Ram != next.Ram)
                SetOverviewTextIfChanged(_referenceChartRam!,
                    next.Ram is { } value ? $"{value:0} %" : "—");
            if (!previous.HasValue || previous.Value.Gpu != next.Gpu)
                SetOverviewTextIfChanged(_referenceChartGpu!,
                    next.Gpu is { } value ? $"{value:0} %" : "—");
            if (!previous.HasValue || previous.Value.Disk != next.Disk)
                SetOverviewTextIfChanged(_referenceChartDisk!,
                    next.Disk is { } value ? $"{value:0} %" : "—");
            if (_cpuGauge != null && next.ClockMhz is { } freq &&
                (!previous.HasValue || previous.Value.ClockMhz != next.ClockMhz))
                SetOverviewTextIfChanged(_cpuGauge.SecondaryText,
                    $"{freq / 1000d:0.00} GHz  |  {Environment.ProcessorCount} vláken");
            if (_gpuGauge != null && next.GpuTemp is { } temp &&
                (!previous.HasValue || previous.Value.GpuTemp != next.GpuTemp ||
                 previous.Value.GpuLabel != next.GpuLabel))
                SetOverviewTextIfChanged(_gpuGauge.SecondaryText,
                    $"{next.GpuLabel}  |  {temp:0} °C");
            _referenceLastHeaderTextKey = next;
        }
        // Meter levels and history/geometry remain independent of text updates.
        ReferenceUpdateLeftMeter(safeCpu ?? 0);
        // Only rebuild the three native smoothed CPU geometries on the existing
        // 4-second history-chart cadence. Gauge values, 22 segments and all
        // text remain live at 2 seconds; resize still renders immediately.
        if (_overviewPerfHistory.Count > 0 &&
            ReferenceCpuPlotDue(refreshPlot, _overviewPerfHistory[^1].Utc, _referenceLastPlotUtc))
            RenderReferenceMainPlot();
    }
}

