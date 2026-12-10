using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    private IntPtr WndProcCore(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam)
    {
        if (message == WmTrayShutdown)
        {
            // Even if the hover GDI/HWND teardown fails, the owner message
            // thread MUST receive WM_QUIT. Do not strand Dispose's join or
            // unwind through an unmanaged window-procedure callback.
            RunTrayShutdownSafely(
                HideHoverPopup,
                () => PostQuitMessage(0),
                ex => LogService.Error("lianli", "Fan tray hover shutdown failed", ex));
            return IntPtr.Zero;
        }
        if (_taskbarCreatedMessage != 0 && message == _taskbarCreatedMessage)
        {
            ReRegisterAfterExplorerRestart();
            return IntPtr.Zero;
        }
        if (NeedsHoverReposition(message))
        {
            // The popup is re-anchored with the new monitor work area and DPI
            // on the next mouse event. Do not touch the Explorer registration.
            HideHoverPopup();
        }
        return WndProcCorePhase(hwnd, message, wParam, lParam);
    }

    // Suppress only input that competes with an already-open native menu.
    // Shell popup-close notifications must still hide a visible hover card,
    // and explicit context-menu notifications remain governed by the
    // reentrancy gate. This is pure so no real tray click is needed in tests.
    internal static bool SuppressTrayInputWhileMenuActive(int code, int menuActive) =>
        menuActive != 0 &&
        (code is WmLButtonUp or WmLButtonDblClk ||
         IsHoverOpenMessage(code));

    // Windows often reports LEFT UP, LEFT DOUBLECLICK, LEFT UP for one
    // double-click. The fan action consumer launches the main app for EACH
    // enqueued OpenFans action, so collapse the entire OS-defined gesture.
    // Environment.TickCount64 is monotonic across local clock adjustments.
    // A clock reset/long overflow fails open rather than locking out clicks.
    internal static bool ShouldQueueFanOpenClick(
        int code, long nowTick, long lastAcceptedTick, uint doubleClickMs)
    {
        if (code is not (WmLButtonUp or WmLButtonDblClk)) return false;
        long interval = doubleClickMs is >= 1 and <= 5000
            ? doubleClickMs : 500;
        return lastAcceptedTick == long.MinValue ||
            nowTick < lastAcceptedTick ||
            nowTick - lastAcceptedTick >= interval;
    }

    // A callback from an unmanaged Win32 window procedure must contain
    // exceptions from fan-profile loading, menu construction, tracking and
    // diagnostics, without changing the fan control/safety loop. The guard
    // is held through error reporting, and ALWAYS released even if reporting
    // itself fails. False means a nested native menu was already active.
    internal static bool TryHandleContextMenuSafely(
        ref int active, Action hideHover, Action showMenu,
        Action<Exception> reportError)
    {
        ArgumentNullException.ThrowIfNull(hideHover);
        ArgumentNullException.ThrowIfNull(showMenu);
        ArgumentNullException.ThrowIfNull(reportError);
        if (!TryAcquireContextMenu(ref active))
            return false;
        try
        {
            try
            {
                hideHover();
                showMenu();
            }
            catch (Exception ex)
            {
                try { reportError(ex); }
                catch { /* Diagnostics must not escape the native WndProc. */ }
            }
            return true;
        }
        finally { ReleaseContextMenu(ref active); }
    }

    // The native context menu pumps its own message loop and can synchronously
    // re-enter WndProc through additional shell click notifications. Acquire
    // before popup teardown/menu creation; release in the caller's finally
    // even when the anchor cannot be obtained or TrackPopupMenuEx throws.
    internal static bool TryAcquireContextMenu(ref int active) =>
        Interlocked.CompareExchange(ref active, 1, 0) == 0;

    internal static void ReleaseContextMenu(ref int active) =>
        Interlocked.Exchange(ref active, 0);

    // Shell cursor positioning occasionally fails during Explorer recovery.
    // Prefer the actual click position; only fall back to a verified icon
    // rectangle, never the uninitialized Win32 POINT (0,0).
    internal static (int X, int Y)? ResolveContextMenuAnchor(
        bool cursorSucceeded, int cursorX, int cursorY,
        bool shellSucceeded, int left, int top, int right, int bottom)
    {
        if (cursorSucceeded) return (cursorX, cursorY);
        if (!HasUsableHoverAnchor(
                shellSucceeded, left, top, right, bottom)) return null;
        return HoverAnchorCenter(left, top, right, bottom);
    }

    // Shell notification-icon menus require a benign WM_NULL posted AFTER
    // TrackPopupMenuEx returns. Without it, subsequent right-click menus can
    // stay stuck or dismiss incorrectly when Explorer changes foreground
    // ownership. The finally also covers cancellation (command 0) and any
    // native interop exception; no wake message is sent for a menu that was
    // never tracked.
    internal static uint TrackContextMenuWithWake(
        Action activateOwner, Func<uint> track, Action<uint> postMessage)
    {
        ArgumentNullException.ThrowIfNull(activateOwner);
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(postMessage);
        activateOwner();
        try { return track(); }
        finally { postMessage(WmNull); }
    }

    private void ShowContextMenu()
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;

        ShowContextMenuPhase(menu);
    }
}