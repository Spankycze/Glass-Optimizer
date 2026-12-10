using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{
    internal static string RunHoverPositionSmoke()
    {
        // Side-taskbars should place the card next to the icon, not hundreds
        // of pixels above it as the original bottom-only logic did.
        var left = CalculateHoverPosition(8, 530, 32, 554,
            48, 0, 1920, 1080, 480, 300);
        var right = CalculateHoverPosition(1880, 530, 1904, 554,
            0, 0, 1872, 1080, 480, 300);
        var top = CalculateHoverPosition(1500, 8, 1524, 36,
            0, 48, 1920, 1080, 480, 300);
        var bottom = CalculateHoverPosition(1820, 1040, 1844, 1064,
            0, 0, 1920, 1040, 480, 300);
        var secondary = CalculateHoverPosition(-60, 1360, -36, 1390,
            -2560, 0, 0, 1350, 684, 468);
        var overflow = CalculateHoverPosition(400, 60, 416, 80,
            0, 0, 1920, 1040, 480, 300);
        if (left != (53, 392) || right != (1387, 392) ||
            top != (1272, 53) || bottom != (1435, 730) ||
            secondary != (-689, 877) || overflow != (168, 90))
            throw new InvalidOperationException(
                $"Tray placement: left={left} right={right} top={top} " +
                $"bottom={bottom} secondary={secondary} overflow={overflow}.");
        if (!HasUsableHoverAnchor(true, 100, 200, 116, 216) ||
            HasUsableHoverAnchor(false, 100, 200, 116, 216) ||
            HasUsableHoverAnchor(true, 100, 200, 100, 216) ||
            HasUsableHoverAnchor(true, 100, 200, 116, 200) ||
            HoverAnchorCenter(1900, 100, 1950, 150) != (1925, 125) ||
            HoverAnchorCenter(-80, 1080, -40, 1120) != (-60, 1100) ||
            HoverAnchorCenter(int.MinValue, -5, int.MaxValue, 7) != (-1, 1))
            throw new InvalidOperationException(
                "Tray anchor validity/monitor centre regression.");
        if (CalculateHoverPosition(
                int.MinValue, 500, int.MaxValue, 516,
                  -1000, 0, 1000, 900, 480, 300) != (-241, 190) ||
            CalculateHoverPosition(
                100, int.MinValue, 116, int.MaxValue,
                 0, 0, 1920, 1080, 480, 300) != (5, 775) ||
            !CanMakeHoverCursorAnchor(int.MinValue, int.MinValue) ||
            !CanMakeHoverCursorAnchor(int.MaxValue - 16, 0) ||
            CanMakeHoverCursorAnchor(int.MaxValue - 15, 0) ||
            CanMakeHoverCursorAnchor(0, int.MaxValue) ||
            !HasUsableHoverWorkArea(-2560, 0, 0, 1440) ||
            !HasUsableHoverWorkArea(0, 0, 1920, 1040) ||
            HasUsableHoverWorkArea(0, 0, 11, 100) ||
            HasUsableHoverWorkArea(500, 0, 400, 300))
            throw new InvalidOperationException(
                "Tray virtual-desktop signed coordinate/work-area regression.");
        if (ResolveContextMenuAnchor(
                true, -2400, 850, false, 0, 0, 0, 0) != (-2400, 850) ||
            ResolveContextMenuAnchor(
                true, 500, 600, true, 10, 20, 30, 40) != (500, 600) ||
            ResolveContextMenuAnchor(
                false, 0, 0, true, -80, 1080, -40, 1120) != (-60, 1100) ||
            ResolveContextMenuAnchor(
                false, 0, 0, true,
                int.MinValue, -5, int.MaxValue, 7) != (-1, 1) ||
            ResolveContextMenuAnchor(
                false, 0, 0, true, 0, 0, 0, 0) is not null ||
            ResolveContextMenuAnchor(
                false, 0, 0, false, 100, 200, 116, 216) is not null)
            throw new InvalidOperationException(
                "Tray context menu cursor/shell anchor fallback regression.");
        foreach ((int workWidth, int workHeight, int dpi) in new[]
        {
            (1920, 1080, 96), (1920, 1080, 288),
            (800, 600, 288), (640, 480, 192), (320, 200, 144)
        })
        {
            var size = CalculateHoverSize(dpi, workWidth, workHeight);
            if (size.Width <= 0 || size.Height <= 0 ||
                size.Width > workWidth - 10 || size.Height > workHeight - 10)
                throw new InvalidOperationException(
                    $"Tray viewport clipped at {workWidth}x{workHeight}, " +
                    $"dpi={dpi}, size={size}.");
            var placement = CalculateHoverPosition(workWidth - 32,
                workHeight - 34, workWidth - 8, workHeight - 10,
                0, 0, workWidth, workHeight, size.Width, size.Height);
            if (placement.X < 5 || placement.Y < 5 ||
                placement.X + size.Width > workWidth - 5 ||
                placement.Y + size.Height > workHeight - 5)
                throw new InvalidOperationException(
                    $"Tray popup outside monitor work area at dpi={dpi}: " +
                    $"size={size} position={placement}.");
        }
        // The compiled --tray-glass-smoke also exercises the context-menu
        // post-track wake sequence without opening any native menu.
        string menuOrder = "";
        uint dismissed = TrackContextMenuWithWake(
            () => menuOrder += "F",
            () => { menuOrder += "T"; return 0u; },
            message =>
            {
                if (message != WmNull)
                    throw new InvalidOperationException("Tray menu wake must be WM_NULL.");
                menuOrder += "N";
            });
        if (dismissed != 0 || menuOrder != "FTN")
            throw new InvalidOperationException("Tray context-menu dismissal wake regression.");
        int menuActive = 0;
        if (!TryAcquireContextMenu(ref menuActive) ||
            TryAcquireContextMenu(ref menuActive) ||
            menuActive != 1)
            throw new InvalidOperationException("Nested tray context menu guard failed.");
        ReleaseContextMenu(ref menuActive);
        if (menuActive != 0 || !TryAcquireContextMenu(ref menuActive))
            throw new InvalidOperationException("Tray context menu guard remained held.");
        ReleaseContextMenu(ref menuActive);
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
        if (!ShouldDispatchTrayMessage(1, 0) ||
            ShouldDispatchTrayMessage(0, 5))
            throw new InvalidOperationException(
                "Tray GetMessageW orderly termination classification regressed.");
        bool nativeMessageFailureObserved = false;
        try { _ = ShouldDispatchTrayMessage(-1, 1400); }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1400)
        {
            nativeMessageFailureObserved = true;
        }
        if (!nativeMessageFailureObserved)
            throw new InvalidOperationException(
                "Tray GetMessageW error was silently accepted as WM_QUIT.");
        int callbackReports = 0, recoveryReports = 0, originalReports = 0;
        IntPtr callbackResult = InvokeTrayWindowProcedureSafely(
            () => throw new InvalidOperationException("synthetic native callback"),
            _ => ReportHoverFailureSafely(
                () => throw new IOException("synthetic popup hide failure"),
                __ => recoveryReports++,
                () => originalReports++));
        if (callbackResult != IntPtr.Zero || recoveryReports != 1 ||
            originalReports != 1 ||
            InvokeTrayWindowProcedureSafely(
                () => new IntPtr(-1), _ => callbackReports++) != new IntPtr(-1) ||
            callbackReports != 0)
            throw new InvalidOperationException(
                "Fan tray unmanaged callback/hover error recovery regression.");
        // Pure HICON cleanup test: the first owned release fails, an OS
        // stock handle is skipped, but a later owned HICON still releases.
        // Do not call DestroyIcon or any actual Windows release API here.
        int iconReleaseCalls = 0, iconReleaseReports = 0;
        int iconsFreed = ReleaseOwnedTrayIconsSafely(
            (new IntPtr(101), true),
            (new IntPtr(202), false),
            (new IntPtr(303), true),
            h =>
            {
                iconReleaseCalls++;
                return h != new IntPtr(101);
            },
            (_, _) =>
            {
                iconReleaseReports++;
                throw new IOException("synthetic HICON cleanup log failure");
            });
        if (iconsFreed != 1 || iconReleaseCalls != 2 || iconReleaseReports != 1)
            throw new InvalidOperationException(
                "Fan tray independently owned HICON cleanup regression.");
        // A real fan tray may reach DisposeCore from both the owner
        // message-loop finally and a direct Dispose call. Model both here:
        // exactly one may release the owned native HWND/HICON resources.
        int cleanupState = 0, nativeCleanupCount = 0;
        if (!TryBeginTrayCleanup(ref cleanupState))
            throw new InvalidOperationException("Tray dispose-once initial gate failed.");
        nativeCleanupCount++;
        if (TryBeginTrayCleanup(ref cleanupState) ||
            TryBeginTrayCleanup(ref cleanupState) ||
            nativeCleanupCount != 1 || cleanupState != 1)
            throw new InvalidOperationException(
                "Tray native DisposeCore cleanup can execute twice.");
        if (!ShouldQueueFanOpenClick(0x0202, 1000, long.MinValue, 500) ||
            ShouldQueueFanOpenClick(0x0203, 1100, 1000, 500) ||
            ShouldQueueFanOpenClick(0x0202, 1150, 1000, 500) ||
            !ShouldQueueFanOpenClick(0x0202, 1500, 1000, 500) ||
            ShouldQueueFanOpenClick(0x0204, 1500, long.MinValue, 500))
            throw new InvalidOperationException(
                "Tray single/double click OpenFans action deduplication regressed.");
        return "FAN_TRAY_POSITION_SMOKE_OK sides=4 secondary=1 overflow=1 compactDpi=5";
    }

    // Explorer may return an empty/stale NOTIFYICONIDENTIFIER rectangle
    // during taskbar recreation, overflow transitions or DPI changes.
    // Never select a monitor from an invalid rectangle.
    internal static bool HasUsableHoverAnchor(
        bool shellSucceeded, int left, int top, int right, int bottom) =>
        shellSucceeded && right > left && bottom > top;

    // Select the display containing the icon CENTRE. Its upper-left pixel
    // may be on an adjacent monitor when a taskbar spans a display boundary.
    // Widen before subtraction to avoid signed overflow on virtual desktops.
    internal static (int X, int Y) HoverAnchorCenter(
        int left, int top, int right, int bottom) =>
        (left + (int)(((long)right - left) / 2),
         top + (int)(((long)bottom - top) / 2));

    // The cursor fallback synthesizes a 16px anchor; never let Win32's
    // signed POINT overflow when the cursor reaches an extreme desktop edge.
    internal static bool CanMakeHoverCursorAnchor(int x, int y) =>
        x <= int.MaxValue - 16 && y <= int.MaxValue - 16;

    // Never position a secondary-monitor card using the primary monitor's
    // work area when native monitor metadata is temporarily unavailable.
    internal static bool HasUsableHoverWorkArea(
        int left, int top, int right, int bottom) =>
        (long)right - left >= 12 && (long)bottom - top >= 12;
}
