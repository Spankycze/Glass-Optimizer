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

    internal readonly record struct AiMeasuredResult(
        int Active, int Recent, double Pp, double Percent,
        string Target, bool TargetReuse, DateTime? VerifiedUtc, double? RamMiB,
        int Managed, int Sleeping, int Blocked,
        int ManagedServices, int ManagedTasks, int ManagedDrivers);

    internal static bool TryAiMeasuredEvaluate(
        AiItemEvidence[] evidence, int count, long nowTicks, byte nowKind,
        bool includeCounts, string? previousTarget, out AiMeasuredResult result)
    {
        result = default;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            byte[] targetBuffer = new byte[16384];
            if (spanky_ai_measured_evaluate(
                    nativeEvs, (uint)count, nowTicks, nowKind, (byte)(includeCounts ? 1 : 0),
                    previousTarget, out int active, out int recent, out double pp, out double percent,
                    out byte reuse, targetBuffer, (uint)(targetBuffer.Length / 2), out uint targetLen,
                    out byte datePresent, out long dateTicks, out byte dateKind,
                    out byte ramPresent, out double ram,
                    out int managed, out int sleeping, out int blocked,
                    out int managedServices, out int managedTasks, out int managedDrivers) != 0)
                return false;
            string target = reuse != 0
                ? previousTarget ?? string.Empty
                : Encoding.Unicode.GetString(targetBuffer, 0, (int)targetLen * 2);
            result = new AiMeasuredResult(
                active, recent, pp, percent, target, reuse != 0,
                DecodeDateTime(datePresent, dateTicks, dateKind),
                ramPresent != 0 ? ram : null,
                managed, sleeping, blocked, managedServices, managedTasks, managedDrivers);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiWorkloadResolve(
        bool statusPresent, long updatedTicks, byte updatedKind, bool gameActive,
        string? workload, bool statusRealIdle, int foregroundPid, long foregroundHwnd,
        string? foregroundProcess, double topCpuPercent, long cpuObservedTicks, byte cpuObservedKind,
        bool realIdle, double loadPercent, long nowTicks, byte nowKind, out int resolved)
    {
        resolved = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_workload_resolve(
                    (byte)(statusPresent ? 1 : 0), updatedTicks, updatedKind,
                    (byte)(gameActive ? 1 : 0), workload, (byte)(statusRealIdle ? 1 : 0),
                    foregroundPid, foregroundHwnd, foregroundProcess, topCpuPercent,
                    cpuObservedTicks, cpuObservedKind, (byte)(realIdle ? 1 : 0), loadPercent,
                    nowTicks, nowKind, out int workloadOut) != 0)
                return false;
            resolved = workloadOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Display texts shared with native ai_maintenance.rs window-status codes.
    internal static string AiWindowStatusText(int code) => code switch
    {
        0 => "OFF: AI disabled",
        1 => "RECOVER: interrupted AI changes",
        2 => "VERIFY: current A/B/A trial",
        3 => "WAIT: fresh CPU/workload telemetry",
        4 => "ACTIVE: foreground monitoring; changes protected",
        5 => "WAIT: quiet CPU evidence",
        6 => "WAIT: memory/CPU/disk recovery",
        7 => "ACTIVE: background monitoring; changes protected",
        8 => "WAIT: another performance experiment",
        9 => "WAIT: fresh trustworthy AI decision",
        10 => "WAIT: AI self-health telemetry",
        12 => "WAIT: stable 2-minute baseline",
        13 => "READY: safe measurable background candidate scan",
        _ => "WAIT: workload confidence",
    };

    internal static string AiRamEvaluateReasonText(int code) => code switch
    {
        1 => "invalid or arithmetically impossible memory-sample mean",
        2 => "physical-memory samples vary too much",
        3 => "restored reference RAM did not recover",
        4 => "physical-memory difference is not conclusive",
        5 => "observed available physical RAM in this A/B/A trial (not permanently freed RAM)",
        _ => "missing, duplicate or invalid physical-memory snapshots",
    };

    internal static string AiRamRegressionReasonText(int code) => code switch
    {
        1 => "unstable or non-restored RAM evidence",
        2 => "no confirmed material RAM regression",
        3 => "candidate has substantially less available physical RAM than restored reference",
        _ => "incomplete RAM evidence",
    };
}
