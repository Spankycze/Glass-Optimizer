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

    internal static string RunReferenceOverviewPolicySmokePhase()
    {
        var now=new DateTime(2026,10,12,4,0,0,DateTimeKind.Utc);
        double left=ReferencePlotTimeX(now.AddSeconds(-60),now,100);
        double mid=ReferencePlotTimeX(now.AddSeconds(-30),now,100);
        double right=ReferencePlotTimeX(now,now,100);
        if (left!=0 || Math.Abs(mid-49)>.01 || Math.Abs(right-98)>.01)
            throw new InvalidOperationException("Reference chart fakes a full minute before samples exist.");
        // Repeated telemetry samples do not change grid geometry; any actual
        // width/height change must still trigger a redraw.
        if (ReferenceGridNeedsResize(400,99,400,99) ||
            !ReferenceGridNeedsResize(401,99,400,99) ||
            !ReferenceGridNeedsResize(400,139,400,99) ||
            !ReferenceGridNeedsResize(400,99,double.NaN,double.NaN))
            throw new InvalidOperationException("Overview grid redraw guard regressed.");
        // A full 30-sample steady history does not need 30 native WinUI
        // PointCollection writes each tick, but a resize forces rendering.
        if (ReferenceNetworkSparkNeedsRedraw(30,30,30,200,33,200,33) ||
            !ReferenceNetworkSparkNeedsRedraw(29,30,30,200,33,200,33) ||
            !ReferenceNetworkSparkNeedsRedraw(30,30,30,201,33,200,33) ||
            !ReferenceNetworkSparkNeedsRedraw(30,30,30,200,43,200,33))
            throw new InvalidOperationException("Network steady sparkline redraw guard regressed.");
        // Disconnected and invalid NIC counters cannot appear as fake traffic.
        if (ReferenceNetworkTotal(8, 3, false) != 0 ||
            ReferenceNetworkTotal(8, 3, true) != 11 ||
            ReferenceNetworkTotal(-5, 2, true) != 2 ||
            ReferenceNetworkTotal(double.NaN, double.PositiveInfinity, true) != 0)
            throw new InvalidOperationException("Overview network traffic sanitization regressed.");
        // Non-finite sensor samples must not produce invalid native chart
        // coordinates, percentages, or segment counts.
        if (ReferenceFiniteCpuPercent(double.NaN)!=0 ||
            ReferenceFiniteCpuPercent(double.PositiveInfinity)!=0 ||
            ReferenceFiniteCpuPercent(double.NegativeInfinity)!=0 ||
            ReferenceFiniteCpuPercent(-30)!=0 ||
            ReferenceFiniteCpuPercent(130)!=100 ||
            Math.Abs(ReferenceFiniteCpuPercent(48.5)-48.5)>.001)
            throw new InvalidOperationException("Overview CPU finite-range policy regressed.");
        if (ReferenceGpuAccent().Color.R<180 ||
            ReferenceDiskAccent().Color.G<170)
            throw new InvalidOperationException("Overview theme reverted to incorrect GPU/disk colors.");
        return "REFERENCE_OVERVIEW_POLICY_SMOKE_OK grid=3x2 cards=6 gpu=magenta disk=green metric=live refresh=2s";
    }
}
