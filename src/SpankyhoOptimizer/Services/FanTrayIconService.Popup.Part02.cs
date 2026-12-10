using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    private void ShowHoverPopup()
    {
        if (!_added) return;
        if (_popupWindow == IntPtr.Zero)
            CreateHoverPopup();
        if (_popupWindow == IntPtr.Zero)
            throw new InvalidOperationException("Unable to create native tray hover window.");
        if (_popupVisible) return;

        TrayRect anchor;
        var id = new TrayNotifyIconIdentifier
        {
            cbSize = (uint)Marshal.SizeOf<TrayNotifyIconIdentifier>(),
            hWnd = _window,
            uID = _id
        };
        bool shellSucceeded = Shell_NotifyIconGetRect(ref id, out anchor) == 0;
        if (!HasUsableHoverAnchor(shellSucceeded,
                anchor.left, anchor.top, anchor.right, anchor.bottom))
        {
            // Explorer sometimes has no rect while the icon is in overflow
            // or its taskbar is being recreated. If the cursor ALSO cannot
            // be located, keep the popup hidden rather than showing it at
            // phantom virtual-desktop coordinates (0,0).
            if (!GetCursorPos(out Point mouse) ||
                !CanMakeHoverCursorAnchor(mouse.X, mouse.Y)) return;
            anchor = new TrayRect { left = mouse.X, right = mouse.X + 16,
                top = mouse.Y, bottom = mouse.Y + 16 };
        }
        var center = HoverAnchorCenter(
            anchor.left, anchor.top, anchor.right, anchor.bottom);
        Point point = new() { X = center.X, Y = center.Y };
        IntPtr monitor = MonitorFromPoint(point, MonitorDefaultNearest);
        if (monitor == IntPtr.Zero) return;
        var info = new TrayMonitorInfo
        {
            cbSize = (uint)Marshal.SizeOf<TrayMonitorInfo>()
        };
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

    private void HideHoverPopup()
    {
        if (_popupWindow != IntPtr.Zero && _popupVisible)
            _ = ShowWindow(_popupWindow, SwHide);
        _popupVisible = false;
        // A queued refresh from the previous hover must not suppress the
        // next card opening or leave a sticky pending bit.
        // Advance epoch so stale messages from the previous hover cannot
        // consume the refresh slot owned by a newly opened hover card.
        int generation = Interlocked.Increment(ref _popupRefreshGeneration);
        if (generation == 0) _ = Interlocked.Increment(ref _popupRefreshGeneration);
        Interlocked.Exchange(ref _popupRefreshQueued, 0);
    }

    private void CreateHoverPopup()
    {
        _popupWindow = CreateWindowExW(
            WsExToolWindow | WsExNoActivate | WsExTopmost | WsExLayered,
            "STATIC", "Glass Optimizer — Tray", WsPopup,
            0, 0, 480, 300, _window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_popupWindow == IntPtr.Zero) return;
        _popupWndProc = PopupWndProc;
        _popupOriginalWndProc = SetWindowLongPtrW(_popupWindow, GwlpWndProc,
            Marshal.GetFunctionPointerForDelegate(_popupWndProc));
        if (_popupOriginalWndProc == IntPtr.Zero)
        {
            _ = DestroyWindow(_popupWindow);
            _popupWindow = IntPtr.Zero;
            throw new InvalidOperationException("Unable to subclass native tray hover card.");
        }
        // Never silently show the old opaque look if the compositor refuses
        // the layered alpha. Destroy the disposable hover window, report a
        // bounded warning, and let the existing one-minute retry rebuild it.
        // Fan safety/control is entirely unaffected by a decorative failure.
        if (!ApplyVerifiedHoverAlpha(_popupWindow, TrayGlassOpacity, out Exception? alphaError))
        {
            DisposeHoverPopup();
            throw new InvalidOperationException(
                "Native tray glass opacity could not be applied and verified.", alphaError);
        }
    }

    // 0 means idle. A nonzero token identifies the particular hover epoch.
    // Old Windows messages are harmless after a hide/reopen cycle.
    private int _popupRefreshQueued;
    private int _popupRefreshGeneration = 1;

    internal static bool TryAcquireHoverRefreshSlot(ref int pending, int generation) =>
        generation != 0 && Interlocked.CompareExchange(ref pending, generation, 0) == 0;

    internal static bool TryAcknowledgeHoverRefreshSlot(ref int pending, int generation) =>
        generation != 0 && Interlocked.CompareExchange(ref pending, 0, generation) == generation;


    private IntPtr PopupWndProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam) =>
        InvokeTrayWindowProcedureSafely(
            () => PopupWndProcCore(hwnd, message, wParam, lParam),
            ex => RecordHoverFailure(
                $"Fan tray hover HWND callback failed message=0x{message:X}", ex));


    [StructLayout(LayoutKind.Sequential)]
    private struct TrayBitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

}
