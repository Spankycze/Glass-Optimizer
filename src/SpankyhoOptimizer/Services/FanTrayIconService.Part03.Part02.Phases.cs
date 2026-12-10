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

    private void DisposeCorePhase()
    {
        try
        {
            if (_originalWndProc != IntPtr.Zero)
                SetWindowLongPtrW(_window, GwlpWndProc, _originalWndProc);
        }
        catch { }

        // Only destroy icons allocated by LoadImageW; stock LoadIconW
        // handles belong to Windows. Every owned handle is released
        // independently: a failing DestroyIcon must not skip later HICONs.
        _ = ReleaseOwnedTrayIconsSafely(
            (_appIcon, _appIconOwned),
            (_warningIcon, _warningIconOwned),
            (_errorIcon, _errorIconOwned),
            h => DestroyIcon(h),
            (h, ex) => LogService.Error(
                "lianli", $"Fan tray icon cleanup failed hIcon=0x{h.ToInt64():X}", ex));

        try
        {
            if (_window != IntPtr.Zero)
                DestroyWindow(_window);
        }
        catch { }
    }
}
