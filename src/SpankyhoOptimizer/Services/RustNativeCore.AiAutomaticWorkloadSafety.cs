using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiAutomaticWorkloadSafetyAbi = 0x000D5600;
    private static int _aiAutomaticWorkloadSafetyAbi = -1;

    private static bool AiAutomaticWorkloadSafetyAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiAutomaticWorkloadSafetyAbi < 0)
                _aiAutomaticWorkloadSafetyAbi =
                    Version >= AiAutomaticWorkloadSafetyAbi ? 1 : 0;
            return _aiAutomaticWorkloadSafetyAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_automatic_workload_safety(
        int operation, int a, int b, int c, int d, int e);

    private static bool TryAiAutomaticWorkloadSafety(
        int operation, int a, int b, int c, int d, int e, out int result)
    {
        result = -1;
        if (!AiAutomaticWorkloadSafetyAvailable)
            return false;
        try
        {
            result = spanky_ai_automatic_workload_safety(operation, a, b, c, d, e);
            return result >= 0;
        }
        catch (EntryPointNotFoundException)
        {
            _aiAutomaticWorkloadSafetyAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }

    internal static bool TryAiAutomaticMaintenanceIntervalSeconds(
        int workloadSeconds, bool smoothPresent, bool smoothFresh,
        int smoothState, out int seconds)
    {
        if (!TryAiAutomaticWorkloadSafety(
                1, workloadSeconds, Flag(smoothPresent), Flag(smoothFresh),
                smoothState, 0, out int result) || result is < 45 or > 240)
        {
            seconds = 0;
            return false;
        }
        seconds = result;
        return true;
    }

    internal static bool TryAiAutomaticCanUploadOwnCloudProfile(
        bool backgroundAllowed, bool smoothPresent, bool smoothFresh,
        int smoothState, bool gameActive, out bool allowed)
    {
        if (!TryAiAutomaticWorkloadSafety(
                2, Flag(backgroundAllowed), Flag(smoothPresent), Flag(smoothFresh),
                smoothState, Flag(gameActive), out int result) ||
            result is < 0 or > 1)
        {
            allowed = false;
            return false;
        }
        allowed = result == 1;
        return true;
    }

}
