using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    internal static string RunHoverPositionSmoke()
    {
        CheckHoverPositionCases();
        CheckHoverAnchorCases();
        CheckTrayMenuTrackingCases();
        CheckTrayDispatchCases();
        return "FAN_TRAY_POSITION_SMOKE_OK sides=4 secondary=1 overflow=1 compactDpi=5";
    }

    // Explorer may return an empty/stale NOTIFYICONIDENTIFIER rectangle
    // during taskbar recreation, overflow transitions or DPI changes.
    // Never select a monitor from an invalid rectangle.
    internal static bool HasUsableHoverAnchor(
        bool shellSucceeded, int left, int top, int right, int bottom) =>
        shellSucceeded && right > left && bottom > top;

    // Select the display containing the icon CENTRE. Its upper-left pixel
    // may be on an adjacent monitor when a taskbar spans a display boundary.
    // Widen before subtraction to avoid signed overflow on virtual desktops.
    internal static (int X, int Y) HoverAnchorCenter(
        int left, int top, int right, int bottom) =>
        (left + (int)(((long)right - left) / 2),
         top + (int)(((long)bottom - top) / 2));

    // The cursor fallback synthesizes a 16px anchor; never let Win32's
    // signed POINT overflow when the cursor reaches an extreme desktop edge.
    internal static bool CanMakeHoverCursorAnchor(int x, int y) =>
        x <= int.MaxValue - 16 && y <= int.MaxValue - 16;

    // Never position a secondary-monitor card using the primary monitor's
    // work area when native monitor metadata is temporarily unavailable.
    internal static bool HasUsableHoverWorkArea(
        int left, int top, int right, int bottom) =>
        (long)right - left >= 12 && (long)bottom - top >= 12;
}
