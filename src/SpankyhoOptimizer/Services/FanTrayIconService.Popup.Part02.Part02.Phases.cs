using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private IntPtr PopupWndProcCorePhase(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam)
    {
        if (message == WmNcHitTest)
            return new IntPtr(HtTransparent); // never steal tray mouse input
        if (message == WmEraseBackground)
            return new IntPtr(1);
        if (message == WmPaint)
        {
            try { DrawHoverPopup(hwnd); }
            catch (Exception ex)
            {
                // A failed decoration must never unwind through a native
                // callback and take down the safety-critical FanAgent.
                RecordHoverFailure("Fan tray hover paint failed", ex);
            }
            return IntPtr.Zero;
        }
        return CallWindowProcW(_popupOriginalWndProc, hwnd, message, wParam, lParam);
    }
}
