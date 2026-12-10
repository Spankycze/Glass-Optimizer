using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{
    internal static string RunNotificationDedupSmoke()
    {
        FanTrayDedupScalingPhase();
        FanTrayDedupHoverPhase();
        var (seconds, oldSends, newSends, composed) = FanTrayDedupSimulationPhase();
        return $"FAN_TRAY_DEDUP_SMOKE_OK same=skip changed=5s warning=immediate error=immediate refresh=46s " +
            $"simulatedSeconds={seconds} baselineShellCalls={oldSends} throttledShellCalls={newSends} " +
            $"baselineFormats={seconds} throttledFormats={composed}";
    }

    public void PumpMessages()
    {
        if (_ownerMessageThread != null &&
            Environment.CurrentManagedThreadId != _ownerManagedThreadId) return;
        while (PeekMessageW(out Msg msg, IntPtr.Zero, 0, 0, PmRemove))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    // Never let a managed error escape the delegate invoked by user32.dll.
    // Apart from context-menu/profile failures, hover-close, DPI updates,
    // Explorer registration and left-click callbacks can all fault too.
    internal static IntPtr InvokeTrayWindowProcedureSafely(
        Func<IntPtr> callback, Action<Exception> reportError)
    {
        ArgumentNullException.ThrowIfNull(callback);
        ArgumentNullException.ThrowIfNull(reportError);
        try { return callback(); }
        catch (Exception ex)
        {
            try { reportError(ex); }
            catch { /* Never throw a secondary diagnostics error into user32. */ }
            return IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam) =>
        InvokeTrayWindowProcedureSafely(
            () => WndProcCore(hwnd, message, wParam, lParam),
            ex => LogService.Error(
                "lianli", $"Fan tray HWND callback failed message=0x{message:X}", ex));


}
