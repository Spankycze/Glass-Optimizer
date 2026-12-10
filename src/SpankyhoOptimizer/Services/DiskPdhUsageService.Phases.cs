using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

internal static partial class DiskPdhUsageService
{

    private static bool TryInitializePhase()
    {
        if (PdhNative.PdhAddEnglishCounterW(_query,
            @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer",
            IntPtr.Zero, out _latencyCounter) != ErrorSuccess)
            _latencyCounter = IntPtr.Zero;

        uint collectStatus = PdhNative.PdhCollectQueryData(_query);
        if (collectStatus != ErrorSuccess)
        {
            uint closeStatus = PdhNative.PdhCloseQuery(_query);
            if (closeStatus != ErrorSuccess)
                LogService.Info("performance", $"PDH_DISK_CLOSE_WARN stage=initial-collect status=0x{closeStatus:X8}");
            _query = IntPtr.Zero;
            _counter = IntPtr.Zero;
            _latencyCounter = IntPtr.Zero;
            Retry.MarkUnavailable();
            return false;
        }

        _initialized = true;
        return true;
    }
}
