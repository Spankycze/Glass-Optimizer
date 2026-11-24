using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int AiMaintenanceSchedulingAbi = 0x000D5100;
    private static int _aiMaintenanceSchedulingAbi = -1;

    private static bool AiMaintenanceSchedulingAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_aiMaintenanceSchedulingAbi < 0)
                _aiMaintenanceSchedulingAbi = Version >= AiMaintenanceSchedulingAbi ? 1 : 0;
            return _aiMaintenanceSchedulingAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_active_observation(uint flags, double cpuLoadPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_discovery_cadence(
        uint flags, long usualTicks, long readOnlyTicks, out long selectedTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_scope_decision(uint flags);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_cycle(int cycle);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_kind_index(int cycle, int offset);

    internal static bool TryAiActiveObservation(
        uint flags, double cpuLoadPercent, out int code)
    {
        code = -1;
        if (!AiMaintenanceSchedulingAvailable)
            return false;
        try
        {
            code = spanky_ai_active_observation(flags, cpuLoadPercent);
            return code is >= 0 and <= 8;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceSchedulingAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiDiscoveryCadence(
        uint flags, long usualTicks, long readOnlyTicks, out long selectedTicks)
    {
        selectedTicks = 0;
        if (!AiMaintenanceSchedulingAvailable)
            return false;
        try
        {
            return spanky_ai_discovery_cadence(
                flags, usualTicks, readOnlyTicks, out selectedTicks) == 1;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceSchedulingAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiScopeDecision(uint flags, out int mask)
    {
        mask = -1;
        if (!AiMaintenanceSchedulingAvailable)
            return false;
        try
        {
            mask = spanky_ai_scope_decision(flags);
            return mask is >= 0 and <= 3;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceSchedulingAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiNextCycle(int cycle, out int next)
    {
        next = 0;
        if (!AiMaintenanceSchedulingAvailable)
            return false;
        try
        {
            next = spanky_ai_next_cycle(cycle);
            return true;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceSchedulingAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAiKindIndex(int cycle, int offset, out int index)
    {
        index = -1;
        if (!AiMaintenanceSchedulingAvailable)
            return false;
        try
        {
            index = spanky_ai_kind_index(cycle, offset);
            return index is >= 0 and <= 2;
        }
        catch (EntryPointNotFoundException) { _aiMaintenanceSchedulingAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
