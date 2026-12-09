using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryAiDangerousAfterApplying(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak, long nowTicks, byte nowKind,
        out bool dangerous)
    {
        dangerous = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_dangerous_after_applying(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam, state,
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            dangerous = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiFreshAvailableMiB(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state, bool gameActive,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak,
        DateTime? previousSampleUtc, DateTime? phaseStartedUtc,
        long nowTicks, byte nowKind, out double? mib)
    {
        mib = null;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(previousSampleUtc, out long prevTicks, out byte prevKind);
        EncodeDateTime(phaseStartedUtc, out long phaseTicks, out byte phaseKind);
        try
        {
            int result = spanky_ai_fresh_available_mib(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam,
                state, (byte)(gameActive ? 1 : 0),
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak,
                (byte)(previousSampleUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                (byte)(phaseStartedUtc.HasValue ? 1 : 0), phaseTicks, phaseKind,
                nowTicks, nowKind, out double value);
            if (result is < 0 or > 1) return false;
            if (result == 1) mib = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
