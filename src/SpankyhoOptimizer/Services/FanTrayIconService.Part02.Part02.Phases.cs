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

    private IntPtr WndProcCorePhase(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam)
    {
        if (message == WmAppTray)
        {
            int raw = unchecked((int)lParam.ToInt64());
            int code = raw & 0xFFFF;

            // TrackPopupMenuEx pumps a nested message loop. Hover-open or
            // left-click shell callbacks delivered while our context menu
            // is active must not put a glass hover card over that menu or
            // enqueue an unsolicited detached OpenFans launch. Keep close,
            // display/DPI and taskbar recovery notifications intact.
            if (SuppressTrayInputWhileMenuActive(
                    code, Volatile.Read(ref _contextMenuActive)))
                return IntPtr.Zero;

            if (code == WmContextMenu || code == WmRButtonUp)
            {
                // The menu loads a persisted fan profile and invokes Win32
                // UI APIs. A corrupt profile/native failure must never
                // unwind across our unmanaged WndProc callback and bring
                // down the safety-critical FanAgent. Nested clicks remain
                // suppressed, and diagnostics are strictly best-effort.
                _ = TryHandleContextMenuSafely(
                    ref _contextMenuActive,
                    HideHoverPopup,
                    ShowContextMenu,
                    ex => LogService.Error(
                        "lianli", "Fan tray context menu unavailable", ex));
                return IntPtr.Zero;
            }

            if (code == WmLButtonUp || code == WmLButtonDblClk)
            {
                HideHoverPopup();
                long nowTick = Environment.TickCount64;
                uint doubleClickMs = GetDoubleClickTime();
                if (ShouldQueueFanOpenClick(
                        code, nowTick, _lastFanOpenClickTick, doubleClickMs))
                {
                    _lastFanOpenClickTick = nowTick;
                    _actions.Enqueue(FanTrayAction.OpenFans);
                }
                return IntPtr.Zero;
            }
            if (code == NinPopupOpen || code == WmMouseMove)
            {
                TryShowHoverPopup();
                return IntPtr.Zero;
            }
            if (code == NinPopupClose)
            {
                HideHoverPopup();
                return IntPtr.Zero;
            }
        }

        return CallWindowProcW(_originalWndProc, hwnd, message, wParam, lParam);
    }
}
