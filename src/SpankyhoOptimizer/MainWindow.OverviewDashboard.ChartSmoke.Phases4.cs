using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunOverviewRamValiditySmokePhase()
    {
        const ulong gib = 1024UL * 1024 * 1024;
        var normal = ComputeOverviewRamSnapshot(8 * gib, 3 * gib, 63);
        var empty = ComputeOverviewRamSnapshot(8 * gib, 8 * gib, 0);
        var full = ComputeOverviewRamSnapshot(8 * gib, 0, 100);
        var failed = ComputeOverviewRamSnapshot(0, 0, 0);
        var invalidAvailable = ComputeOverviewRamSnapshot(8 * gib, 9 * gib, 50);
        var invalidLoad = ComputeOverviewRamSnapshot(8 * gib, 4 * gib, 101);
        var huge = ComputeOverviewRamSnapshot(ulong.MaxValue, ulong.MaxValue, 0);
        if (normal.Percent != 63 || normal.UsedGb != 5 ||
            normal.TotalGb != 8 ||
            empty.Percent != 0 || empty.UsedGb != 0 ||
            full.Percent != 100 || full.UsedGb != 8 ||
            failed.Percent != null || invalidAvailable.Percent != null ||
            invalidLoad.Percent != null || huge.Percent != 0 ||
            !double.IsFinite(huge.TotalGb) ||
            !FormatOverviewRamSummary(failed).Contains("nedostupn", StringComparison.Ordinal) ||
            !FormatOverviewRamSummary(normal).Contains("63%", StringComparison.Ordinal))
            throw new InvalidOperationException("RAM native snapshot validity/summary regression.");

        var ramPoints = new PointCollection();
        if (AppendOverviewOptionalMetricPoint(ramPoints, failed.Percent, 38) ||
            !AppendOverviewOptionalMetricPoint(ramPoints, empty.Percent, 138) ||
            !AppendOverviewOptionalMetricPoint(ramPoints, normal.Percent, 238) ||
            ramPoints.Count != 2 ||
            Math.Abs(ramPoints[0].Y - 78) > 0.001 ||
            Math.Abs(ramPoints[1].Y - 35.16) > 0.001)
            throw new InvalidOperationException("RAM missing/true-zero history graph regression.");
        return "OVERVIEW_RAM_VALIDITY_OK cases=12 unavailableNotZero=true " +
            "nativeValidation=true trueZero=true full=true hugeSafe=true " +
            "summaryExplicit=true chartRecovered=true writes=0";
    }
}

