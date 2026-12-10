using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private static void CheckTrayDispatchCasesPhase()
    {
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
    }
}
