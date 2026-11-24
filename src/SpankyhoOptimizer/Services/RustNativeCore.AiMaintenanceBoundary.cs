using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiMaintenanceBoundaryAbi = 0x000D5300;
    private static int _aiMaintenanceBoundaryAbi = -1;

    private static bool AiMaintenanceBoundaryAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiMaintenanceBoundaryAbi < 0)
                _aiMaintenanceBoundaryAbi = Version >= AiMaintenanceBoundaryAbi ? 1 : 0;
            return _aiMaintenanceBoundaryAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_maintenance_boundary(
        byte present, byte interruptedRecoveryPending, byte smoothnessStillSafe,
        byte statusFresh, byte nowKind, byte gameActive, byte realIdle,
        byte updatedKind, double loadPercent, int workload);

    internal static bool TryAiMaintenanceBoundary(
        bool present, bool interruptedRecoveryPending, bool smoothnessStillSafe,
        bool statusFresh, DateTimeKind nowKind, bool gameActive, bool realIdle,
        DateTimeKind updatedKind, double loadPercent, int workload, out bool allowed)
    {
        allowed = false;
        if (!AiMaintenanceBoundaryAvailable)
            return false;
        try
        {
            int result = spanky_ai_maintenance_boundary(
                (byte)(present ? 1 : 0),
                (byte)(interruptedRecoveryPending ? 1 : 0),
                (byte)(smoothnessStillSafe ? 1 : 0),
                (byte)(statusFresh ? 1 : 0),
                (byte)nowKind,
                (byte)(gameActive ? 1 : 0),
                (byte)(realIdle ? 1 : 0),
                (byte)updatedKind,
                loadPercent, workload);
            if (result is < 0 or > 1)
                return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceBoundaryAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
