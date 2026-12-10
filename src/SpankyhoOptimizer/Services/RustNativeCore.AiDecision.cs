// Quiet-window, decision and engine-2 answers with their reason text.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_append_decision(
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long newTicks, byte newKind, double newLoad);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_decision_compute(
        int workload, byte realIdle, byte gameActive, double loadPercent,
        long nowTicks, byte nowKind, byte healthPresent, long healthTicks, byte healthKind,
        double healthPressure, int healthInterval, byte requireFreshSelfHealth, byte trustedOverhead,
        out int confidence, out int interval, out byte allow,
        out double roundedLoad, out double roundedPressure, out byte reason);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_engine2_evaluate(
        byte contextPresent, long contextTicks, byte contextKind, int workload,
        byte realIdle, byte gameActive, double loadPercent, double selfPressure,
        int maintenanceIntervalSeconds, int confidence, byte allowBackgroundMutation,
        long nowTicks, byte nowKind, byte experimentActive,
        out int phase, out int confidenceOut, out int intervalOut, out byte reason);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_process_cpu(long deltaTicks, long elapsedTicks, int processors);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_reason_text(uint table, int code,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 3)] char[]? output,
        uint capacity, out uint length);
    internal static bool TryAiReasonText(uint table, int code, out string text)
    {
        text = string.Empty;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            if (spanky_ai_reason_text(table, code, null, 0, out uint length) != 1 ||
                length > ReasonMaxText)
                return false;
            if (length == 0) return true;
            var buffer = new char[(int)length];
            if (spanky_ai_reason_text(table, code, buffer, length, out uint written) != 1 ||
                written != length)
                return false;
            text = new string(buffer);
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiQuietAppendDecision(
        long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long newTicks, byte newKind, double newLoad, out int action)
    {
        action = 0;
        if (count is < 0 or > 4096 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            int result = spanky_ai_quiet_append_decision(
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                newTicks, newKind, newLoad);
            if (result is < 0 or > 3) return false;
            action = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiDecisionCompute(
        int workload, bool realIdle, bool gameActive, double loadPercent,
        long nowTicks, byte nowKind, bool healthPresent, long healthTicks, byte healthKind,
        double healthPressure, int healthInterval, bool requireFreshSelfHealth, bool trustedOverhead,
        out int confidence, out int interval, out bool allow,
        out double roundedLoad, out double roundedPressure, out int reason)
    {
        confidence = 0; interval = 60; allow = false;
        roundedLoad = -1; roundedPressure = 0; reason = 20;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            if (spanky_ai_decision_compute(
                    workload, (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), loadPercent,
                    nowTicks, nowKind, (byte)(healthPresent ? 1 : 0), healthTicks, healthKind,
                    healthPressure, healthInterval, (byte)(requireFreshSelfHealth ? 1 : 0),
                    (byte)(trustedOverhead ? 1 : 0),
                    out int conf, out int intv, out byte allowByte,
                    out double load, out double pressure, out byte reasonCode) != 0)
                return false;
            if (conf is < 0 or > 100 || intv is < 45 or > 240 || reasonCode > 20)
                return false;
            confidence = conf; interval = intv; allow = allowByte != 0;
            roundedLoad = load; roundedPressure = pressure; reason = reasonCode;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiEngine2Evaluate(
        bool contextPresent, long contextTicks, byte contextKind, int workload,
        bool realIdle, bool gameActive, double loadPercent, double selfPressure,
        int maintenanceIntervalSeconds, int confidence, bool allowBackgroundMutation,
        long nowTicks, byte nowKind, bool experimentActive,
        out int phase, out int decisionConfidence, out int nextObservationSeconds, out int reason)
    {
        phase = 0; decisionConfidence = 0; nextObservationSeconds = 60; reason = 20;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            if (spanky_ai_engine2_evaluate(
                    (byte)(contextPresent ? 1 : 0), contextTicks, contextKind, workload,
                    (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), loadPercent, selfPressure,
                    maintenanceIntervalSeconds, confidence, (byte)(allowBackgroundMutation ? 1 : 0),
                    nowTicks, nowKind, (byte)(experimentActive ? 1 : 0),
                    out int phaseOut, out int confOut, out int intOut, out byte reasonCode) != 0)
                return false;
            if (phaseOut is < 0 or > 2 || confOut is < 0 or > 100 ||
                intOut is < 45 or > 240 || (reasonCode > 20 && reasonCode != 255))
                return false;
            phase = phaseOut; decisionConfidence = confOut;
            nextObservationSeconds = intOut; reason = reasonCode;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static string AiDecisionReasonText(int code) => code switch
    {
        0 => "stable",
        1 => "interactive workload",
        2 => "game active",
        3 => "user activity",
        4 => "high load",
        5 => "self pressure",
        6 => "unknown workload",
        7 => "invalid load telemetry",
        8 => "invalid decision timestamp",
        9 => "current AI self telemetry unavailable",
        10 => "stable background window",
        11 => "rounded telemetry admission boundary",
        12 => "stale decision context",
        13 => "invalid decision metadata",
        14 => "invalid system telemetry",
        15 => "system pressure protected",
        16 => "user activity protected",
        17 => "foreground workload protected",
        18 => "another experiment active",
        19 => "stable measured trial window",
        _ => "native decision core unavailable",
    };
    internal static bool TryAiCpuLoadSelect(double? hardwarePercent, double processPercent, out double selected)
    {
        selected = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            selected = spanky_ai_cpu_load_select(hardwarePercent ?? double.NaN, processPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TryAiCpuLoadTrySelect(
        double? hardwarePercent, double processPercent, bool representativeNativeCoverage,
        out double selectedPercent, out AiCpuLoadSource source)
    {
        selectedPercent = 0;
        source = AiCpuLoadSource.Unknown;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            int ok = spanky_ai_cpu_load_try_select(
                hardwarePercent ?? double.NaN, processPercent,
                (byte)(representativeNativeCoverage ? 1 : 0), out double sel, out byte src);
            selectedPercent = sel;
            source = (AiCpuLoadSource)src;
            return ok == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
