using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeTitleBarService
{

    public static bool TryVerifyPhase(IntPtr hwnd, bool dark, out string detail)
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
}

