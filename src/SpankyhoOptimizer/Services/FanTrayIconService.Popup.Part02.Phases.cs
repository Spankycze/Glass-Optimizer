using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private void ShowHoverPopupPhase(TrayRect anchor, IntPtr monitor, TrayMonitorInfo info)
    {
        if (!GetMonitorInfoW(monitor, ref info) ||
            !HasUsableHoverWorkArea(
                info.rcWork.left, info.rcWork.top,
                info.rcWork.right, info.rcWork.bottom)) return;
        TrayRect work = info.rcWork;

        int dpi = 96;
        try { dpi = (int)Math.Clamp(GetDpiForWindow(_window), 96u, 288u); }
        catch (EntryPointNotFoundException) { }
        try
        {
            if (GetDpiForMonitor(monitor, 0, out uint monitorDpi, out _) == 0)
                dpi = (int)Math.Clamp(monitorDpi, 96u, 288u);
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { }
        (int width, int height) = CalculateHoverSize(
            dpi,
            (int)Math.Clamp((long)work.right - work.left, 1, int.MaxValue),
            (int)Math.Clamp((long)work.bottom - work.top, 1, int.MaxValue));

        (int x, int y) = CalculateHoverPosition(
            anchor.left, anchor.top, anchor.right, anchor.bottom,
            work.left, work.top, work.right, work.bottom, width, height);
        // Apply clipping BEFORE making the popup visible so there is never
        // an initial square white or transparent frame on the desktop.
        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1,
            Math.Max(4, (int)Math.Round(18d * width / 480)),
            Math.Max(4, (int)Math.Round(18d * width / 480)));
        if (region == IntPtr.Zero)
            throw new InvalidOperationException("Unable to create rounded tray popup clipping region.");
        if (SetWindowRgn(_popupWindow, region, false) == 0)
        {
            _ = DeleteObject(region);
            throw new InvalidOperationException(
                $"SetWindowRgn returned zero for tray popup {_popupWindow} ({width}x{height}); clipping was not applied.");
        }
        // SetWindowRgn takes ownership of the region on success.
        _popupVisible = SetWindowPos(_popupWindow, new IntPtr(-1), x, y,
            width, height, SwpNoActivate | SwpShowWindow);
        if (!_popupVisible)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),
                "Unable to position native tray popup.");
        _ = InvalidateRect(_popupWindow, IntPtr.Zero, false);
    }
}
