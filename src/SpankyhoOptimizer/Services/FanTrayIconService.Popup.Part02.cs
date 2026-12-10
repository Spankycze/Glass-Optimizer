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
        ShowHoverPopupPhase(anchor, monitor, info);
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