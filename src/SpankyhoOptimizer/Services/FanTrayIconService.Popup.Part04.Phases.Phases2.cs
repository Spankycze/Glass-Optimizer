using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private static void CheckTrayMenuTrackingCasesPhase()
    {
        if (!SuppressTrayInputWhileMenuActive(0x0202, 1) ||
            !SuppressTrayInputWhileMenuActive(0x0203, 1) ||
            !SuppressTrayInputWhileMenuActive((int)WmMouseMove, 1) ||
            !SuppressTrayInputWhileMenuActive((int)NinPopupOpen, 1) ||
            SuppressTrayInputWhileMenuActive((int)NinPopupClose, 1) ||
            SuppressTrayInputWhileMenuActive(0x007B, 1) ||
            SuppressTrayInputWhileMenuActive((int)WmMouseMove, 0))
            throw new InvalidOperationException(
                "Tray native modal menu must suppress left-click/hover input only.");
        int safeMenuActive = 0, safeMenuErrors = 0;
        if (!TryHandleContextMenuSafely(ref safeMenuActive,
                () => { },
                () => throw new InvalidOperationException("synthetic menu failure"),
                _ => { safeMenuErrors++; throw new IOException("synthetic log failure"); }) ||
            safeMenuActive != 0 || safeMenuErrors != 1 ||
            !TryAcquireContextMenu(ref safeMenuActive))
            throw new InvalidOperationException(
                "Tray unmanaged context menu error escaped or leaked guard.");
        ReleaseContextMenu(ref safeMenuActive);
        // Compiled EXE also checks fault-contained tray shutdown and cleanup;
        // these are fake delegates, never real native HWND destruction.
        int simulatedQuit = 0, simulatedCleanupReports = 0;
        RunTrayShutdownSafely(
            () => throw new InvalidOperationException("synthetic hide failure"),
            () => simulatedQuit++,
            _ => { simulatedCleanupReports++; throw new IOException("synthetic logging failure"); });
        if (simulatedQuit != 1 || simulatedCleanupReports != 1 ||
            TryTrayCleanupSafely(
                () => throw new InvalidOperationException("synthetic GDI teardown"),
                _ => { throw new IOException("synthetic cleanup log failure"); }))
            throw new InvalidOperationException(
                "Fan tray shutdown did not contain failure and request exit.");
    }
}
