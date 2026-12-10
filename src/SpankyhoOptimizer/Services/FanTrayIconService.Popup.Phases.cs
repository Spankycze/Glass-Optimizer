using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    internal static (int X, int Y) CalculateHoverPositionPhase(
        int anchorLeft, int anchorTop, int anchorRight, int anchorBottom,
        int workLeft, int workTop, int workRight, int workBottom,
        int width, int height)
    {
        const int gap = 10, margin = 5;
        // The native virtual desktop may include monitors at negative
        // coordinates. Subtracting two signed Win32 coordinates and then
        // adding popup dimensions as int can wrap BEFORE the work-area clamp.
        // Use the same overflow-safe icon centre as MonitorFromPoint.
        var centre = HoverAnchorCenter(
            anchorLeft, anchorTop, anchorRight, anchorBottom);
        long x = (long)centre.X - width / 2;
        long y = (long)anchorTop - height - gap;
        if (anchorRight <= workLeft) // Left taskbar
        {
            x = (long)anchorRight + gap;
            y = (long)centre.Y - height / 2;
        }
        else if (anchorLeft >= workRight) // Right taskbar
        {
            x = (long)anchorLeft - width - gap;
            y = (long)centre.Y - height / 2;
        }
        else if (anchorBottom <= workTop) // Top taskbar
            y = (long)anchorBottom + gap;
        else if (y < (long)workTop + margin) // Overflow flyout near the top
            y = (long)anchorBottom + gap;

        // Do the clamp in widened arithmetic too. The final HWND position
        // remains representable even with invalid/extreme monitor metadata.
        long minX = Math.Clamp((long)workLeft + margin, int.MinValue, int.MaxValue);
        long minY = Math.Clamp((long)workTop + margin, int.MinValue, int.MaxValue);
        long maxX = Math.Clamp(
            Math.Max(minX, (long)workRight - width - margin), int.MinValue, int.MaxValue);
        long maxY = Math.Clamp(
            Math.Max(minY, (long)workBottom - height - margin), int.MinValue, int.MaxValue);
        return ((int)Math.Clamp(x, minX, maxX),
                (int)Math.Clamp(y, minY, maxY));
    }
}

