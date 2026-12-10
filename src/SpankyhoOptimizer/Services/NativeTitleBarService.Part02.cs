using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeTitleBarService
{
    public static void VerifyGlassResizeEdges(IntPtr hwnd)
    {
        if (RustNativeCore.TryTitleBarVerifyResizeEdges(hwnd, out var probe))
        {
            if (probe.Status == 0) return;
            if (probe.Status == 1) throw new InvalidOperationException("Resize client rectangle unavailable");
            if (probe.Status == 2) throw new InvalidOperationException("Resize origin unavailable");
            throw new InvalidOperationException($"Glass resize hit-test failed x={probe.FailedX} y={probe.FailedY} actual={probe.Actual} expected={probe.Expected}");
        }
        if (!GetClientRect(hwnd, out var client)) throw new InvalidOperationException("Resize client rectangle unavailable");
        var origin = new NativePoint();
        if (!ClientToScreen(hwnd,ref origin)) throw new InvalidOperationException("Resize origin unavailable");
        var probes = new[] { (3, client.Bottom/2, 10), (client.Right-3, client.Bottom/2,11),
            (client.Right/2,3,12), (client.Right/2,client.Bottom-3,15) };
        foreach (var (x,y,expected) in probes)
        {
            int sx=origin.X+x,sy=origin.Y+y;
            var packed = new IntPtr(unchecked((int)((uint)(ushort)sx | ((uint)(ushort)sy << 16))));
            int actual=SendMessageW(hwnd,0x84,IntPtr.Zero,packed).ToInt32(); // WM_NCHITTEST: query only, no input injection.
            if(actual != expected) throw new InvalidOperationException($"Glass resize hit-test failed x={x} y={y} actual={actual} expected={expected}");
        }
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetPopupWindowStyle(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetPopupWindowStyle(IntPtr hwnd, int index, IntPtr value);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    public static bool TryRemovePopupNativeFrame(IntPtr hwnd, out int error)
    {
        error = 0;
        if (hwnd == IntPtr.Zero) { error = -1; return false; }
        if (RustNativeCore.TryTitleBarRemovePopupFrame(hwnd, out bool removed, out error))
            return removed;
        const int styleIndex = -16;
        const long captionAndBorder = 0x00C00000L;
        const uint frameChangedNoActivate = 0x0037; // FRAMECHANGED | NOMOVE | NOSIZE | NOZORDER | NOACTIVATE
        long before = GetPopupWindowStyle(hwnd, styleIndex).ToInt64();
        if (before == 0) { error = Marshal.GetLastWin32Error(); return false; }
        long after = before & ~captionAndBorder;
        if (after == before) return true;
        if (SetPopupWindowStyle(hwnd, styleIndex, new IntPtr(after)) == IntPtr.Zero)
        { error = Marshal.GetLastWin32Error(); return false; }
        if (SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, frameChangedNoActivate) &&
            (GetPopupWindowStyle(hwnd, styleIndex).ToInt64() & captionAndBorder) == 0) return true;
        error = Marshal.GetLastWin32Error();
        if (error == 0) error = -2;
        // Restore the previous style if frame recalculation fails. Never touch the owner window.
        SetPopupWindowStyle(hwnd, styleIndex, new IntPtr(before));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, frameChangedNoActivate);
        return false;
    }

    public static bool TryRoundCorners(IntPtr hwnd, out int error)
    {
        if (hwnd == IntPtr.Zero) { error = -1; return false; }
        if (RustNativeCore.TryTitleBarRoundCorners(hwnd, out bool rounded, out error))
            return rounded;
        uint preference = 2; // DWMWCP_ROUND, DWMWA_WINDOW_CORNER_PREFERENCE
        error = DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(uint));
        return error == 0;
    }

    public static bool TryApplyGlassBorder(IntPtr hwnd, bool dark, out int error)
    {
        error = 0;
        if (hwnd == IntPtr.Zero) { error = -1; return false; }
        if (RustNativeCore.TryTitleBarApplyGlassBorder(hwnd, dark, out bool applied, out error))
            return applied;
        // Native compositor owns depth/shadow. No colored outline is requested.
        uint rendering = 2; // DWMWA_NCRENDERING_POLICY / DWMNCRP_ENABLED
        int policyResult = DwmSetWindowAttribute(hwnd,2,ref rendering,sizeof(uint));
        var margins = new FrameMargins { Left = 1, Right = 1, Top = 1, Bottom = 1 };
        int frameResult = DwmExtendFrameIntoClientArea(hwnd,ref margins);
        uint border = DwmColorNone;
        int borderResult = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(uint));
        error = borderResult != 0 ? borderResult : policyResult != 0 ? policyResult : frameResult;
        return error == 0;
    }

    public static bool TryApply(IntPtr hwnd, bool dark, out int error)
    {
        error = 0;
        if (hwnd == IntPtr.Zero) { error = -1; return false; }
        if (RustNativeCore.TryTitleBarApplyColors(hwnd, dark, out bool applied, out error))
            return applied;

        uint caption = dark ? ColorRef(12, 16, 53) : ColorRef(247, 248, 252);
        uint text = dark ? ColorRef(238, 240, 246) : ColorRef(30, 33, 43);
        uint border = caption;

        int captionResult = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(uint));
        int textResult = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(uint));
        int borderResult = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(uint));
        error = captionResult != 0 ? captionResult : textResult != 0 ? textResult : borderResult;
        return error == 0;
    }

    public static bool TryVerify(IntPtr hwnd, bool dark, out string detail)
    {
        if (hwnd != IntPtr.Zero && RustNativeCore.TryTitleBarVerifyCaptionPixels(hwnd, dark, out var probe))
        {
            if (probe.Status == 1) { detail = "GetWindowRect failed."; return false; }
            if (probe.Status == 2) { detail = $"Window width invalid: {probe.Width}."; return false; }
            if (probe.Status == 3) { detail = $"DwmFlush failed: {probe.FlushHr}."; return false; }
            if (probe.Status == 4) { detail = "GetDC failed."; return false; }
            bool ok = probe.P1 == probe.Expected && probe.P2 == probe.Expected && probe.P3 == probe.Expected;
            detail = $"expected=0x{probe.Expected:X6} captionPixels=0x{probe.P1:X6}/0x{probe.P2:X6}/0x{probe.P3:X6}";
            return ok;
        }
        uint expected = dark ? ColorRef(12, 16, 53) : ColorRef(247, 248, 252);
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
        {
            detail = "GetWindowRect failed.";
            return false;
        }

        int width = rect.Right - rect.Left;
        if (width < 240)
        {
            detail = $"Window width invalid: {width}.";
            return false;
        }

        int flushResult = DwmFlush();
        if (flushResult != 0)
        {
            detail = $"DwmFlush failed: {flushResult}.";
            return false;
        }

        IntPtr dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            detail = "GetDC failed.";
            return false;
        }

        try
        {
            uint p1 = GetPixel(dc, rect.Left + width / 3, rect.Top + 10) & 0x00FFFFFF;
            uint p2 = GetPixel(dc, rect.Left + width / 2, rect.Top + 10) & 0x00FFFFFF;
            uint p3 = GetPixel(dc, rect.Right - 200, rect.Top + 10) & 0x00FFFFFF;
            bool ok = p1 == expected && p2 == expected && p3 == expected;
            detail = $"expected=0x{expected:X6} captionPixels=0x{p1:X6}/0x{p2:X6}/0x{p3:X6}";
            return ok;
        }
        finally { _ = ReleaseDC(IntPtr.Zero, dc); }
    }

    private static uint ColorRef(byte r, byte g, byte b) =>
        (uint)(r | (g << 8) | (b << 16));

    // WinUI paints the client area from the window class brush for every frame
    // that has no XAML content yet: the first frames after Activate and the
    // close animation after the island is unloaded. The framework class ships a
    // COLOR_WINDOW brush, which is white whenever the system app colors are
    // light, so a dark shell flashed white on open and on close.
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW", ExactSpelling = true)]
    private static extern IntPtr GetClassLongPtr(IntPtr window, int index);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW", ExactSpelling = true)]
    private static extern IntPtr SetClassLongPtr(IntPtr window, int index, IntPtr value);

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateSolidBrush(uint color);

    public static void ApplyClassBackground(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero) return;
        if (RustNativeCore.TryTitleBarApplyClassBackground(hwnd, dark, out int outcome, out uint rustColor))
        {
            if (outcome == 1)
                LogService.Info("window", "CLASS_BACKGROUND color=0x" + rustColor.ToString("X6"));
            else if (outcome == 0)
                LogService.Error("window", "CLASS_BACKGROUND_REJECTED color=0x" + rustColor.ToString("X6"));
            return;
        }
        uint color = dark ? ColorRef(12, 16, 53) : ColorRef(247, 248, 252);
        ref IntPtr brush = ref dark ? ref _darkBrush : ref _lightBrush;
        // A class brush is shared by every window of the class, so the class
        // value itself is the idempotency check. An unassigned cache holds 0,
        // which never equals a real class background.
        if (GetClassLongPtr(hwnd, GclpHbrBackground) == brush) return;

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
