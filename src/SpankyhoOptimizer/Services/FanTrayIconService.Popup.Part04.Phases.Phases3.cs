using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private static void CheckHoverPositionCasesPhase()
    {
        if (!HasUsableHoverAnchor(true, 100, 200, 116, 216) ||
            HasUsableHoverAnchor(false, 100, 200, 116, 216) ||
            HasUsableHoverAnchor(true, 100, 200, 100, 216) ||
            HasUsableHoverAnchor(true, 100, 200, 116, 200) ||
            HoverAnchorCenter(1900, 100, 1950, 150) != (1925, 125) ||
            HoverAnchorCenter(-80, 1080, -40, 1120) != (-60, 1100) ||
            HoverAnchorCenter(int.MinValue, -5, int.MaxValue, 7) != (-1, 1))
            throw new InvalidOperationException(
                "Tray anchor validity/monitor centre regression.");
        if (CalculateHoverPosition(
                int.MinValue, 500, int.MaxValue, 516,
                  -1000, 0, 1000, 900, 480, 300) != (-241, 190) ||
            CalculateHoverPosition(
                100, int.MinValue, 116, int.MaxValue,
                 0, 0, 1920, 1080, 480, 300) != (5, 775) ||
            !CanMakeHoverCursorAnchor(int.MinValue, int.MinValue) ||
            !CanMakeHoverCursorAnchor(int.MaxValue - 16, 0) ||
            CanMakeHoverCursorAnchor(int.MaxValue - 15, 0) ||
            CanMakeHoverCursorAnchor(0, int.MaxValue) ||
            !HasUsableHoverWorkArea(-2560, 0, 0, 1440) ||
            !HasUsableHoverWorkArea(0, 0, 1920, 1040) ||
            HasUsableHoverWorkArea(0, 0, 11, 100) ||
            HasUsableHoverWorkArea(500, 0, 400, 300))
            throw new InvalidOperationException(
                "Tray virtual-desktop signed coordinate/work-area regression.");
    }
}
