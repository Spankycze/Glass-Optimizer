using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeTitleBarService
{

    public static void ApplyClassBackgroundPhase(IntPtr hwnd, uint color, IntPtr brush)
    {
        if (brush == IntPtr.Zero)
        {
            brush = CreateSolidBrush(color);
            if (brush == IntPtr.Zero) return;
        }

        _ = SetClassLongPtr(hwnd, GclpHbrBackground, brush);
        if (GetClassLongPtr(hwnd, GclpHbrBackground) != brush)
        {
            // The class kept its own background, so nothing references this
            // brush and it can be released here.
            _ = DeleteObject(brush);
            brush = IntPtr.Zero;
            LogService.Error("window", "CLASS_BACKGROUND_REJECTED color=0x" + color.ToString("X6"));
            return;
        }

        // The brush stays cached and referenced by the class for the life of
        // the process; releasing it would leave the class pointing at a
        // deleted object while an erase is still in flight.
        LogService.Info("window", "CLASS_BACKGROUND color=0x" + color.ToString("X6"));
    }
}
