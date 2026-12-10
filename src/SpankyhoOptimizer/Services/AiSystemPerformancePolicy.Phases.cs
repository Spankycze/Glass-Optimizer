using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemPerformanceProbe
{

    private async Task<(bool Handled, AiSystemPerformanceSample? EarlySample, DateTime Now, double Cpu, double UsedMb, long ElapsedTicks, (nint Handle, int ProcessId) ForegroundBefore, bool ForegroundFound, string ForegroundName, double ForegroundAppCpu, int ProcessorCount, IReadOnlyList<RustNativeCore.ProcessCpuSnapshotRow> NativeSnapshot, bool Warmed, bool NativeCpuReadable, bool NativeMemoryReadable, bool MemoryValuesValid)> SampleCoreSetupPhaseAsync(CancellationToken token)
    {
        long sampleStart = Stopwatch.GetTimestamp();
        token.ThrowIfCancellationRequested();
        DateTime now = DateTime.UtcNow;
        bool nativeCpuReadable = ReadSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        ulong total = kernel + user;
        bool warmed = nativeCpuReadable && AiNativeSamplingValidity.CanCompareCpu(
            _lastNativeCpuReadable, _at, now, _total, total, _idle, idle);
        long elapsedTicks = (now - _at).Ticks;
        double cpu = RustNativeCore.SampleCpu(warmed, idle, _idle, total, _total);
        _idle = idle; _total = total; _at = now;
        _lastNativeCpuReadable = nativeCpuReadable;
        bool nativeMemoryReadable = ReadPhysicalMemory(out ulong totalPhys, out ulong availPhys);
        bool memoryValuesValid = AiNativeSamplingValidity.TryUsedMemoryMb(totalPhys, availPhys, out double usedMb);
        var foregroundBefore = ForegroundProcessProbe.GetWindowIdentity();
        bool foregroundFound = false;
        string foregroundName = string.Empty;
        double foregroundAppCpu = 0;
        int processorCount = Environment.ProcessorCount;
        var nativeSnapshot = _cpuHistory.BeginSnapshot();
        if (nativeSnapshot is null)
        {
            return (true, new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty,
                null, false, "NativeCore process CPU snapshot unavailable",
                string.Empty, double.NaN), now, cpu, usedMb, elapsedTicks, foregroundBefore, foregroundFound, foregroundName, foregroundAppCpu, processorCount, null!, warmed, nativeCpuReadable, nativeMemoryReadable, memoryValuesValid);
        }
        return (false, null, now, cpu, usedMb, elapsedTicks, foregroundBefore, foregroundFound, foregroundName, foregroundAppCpu, processorCount, nativeSnapshot, warmed, nativeCpuReadable, nativeMemoryReadable, memoryValuesValid);
    }

    private (bool Handled, AiSystemPerformanceSample? EarlySample, bool Valid, string Reason, string ObservedComponents, (nint Handle, int ProcessId) ForegroundAfterEnumeration, double ForegroundAppCpu, bool ForegroundFound, string ForegroundName) SampleCoreEnumPhase(
        CancellationToken token, DateTime now, double cpu, double usedMb, long elapsedTicks, (nint Handle, int ProcessId) foregroundBefore, bool foregroundFound, string foregroundName, double foregroundAppCpu, int processorCount, IReadOnlyList<RustNativeCore.ProcessCpuSnapshotRow> nativeSnapshot, bool warmed, bool nativeCpuReadable, bool nativeMemoryReadable, bool memoryValuesValid)
    {
        return SampleCoreEnumPhasePhase(token, now, cpu, usedMb, elapsedTicks, foregroundBefore, foregroundFound, foregroundName, foregroundAppCpu, processorCount, nativeSnapshot, warmed, nativeCpuReadable, nativeMemoryReadable, memoryValuesValid);
    }

    private async Task<AiSystemPerformanceSample> SampleCoreProbePhaseAsync(
        CancellationToken token, DateTime now, double cpu, double usedMb, (nint Handle, int ProcessId) foregroundBefore, (nint Handle, int ProcessId) foregroundAfterEnumeration, bool foregroundFound, string foregroundName, double foregroundAppCpu, string observedComponents, bool valid, string reason)
    {
        long sampleStart = Stopwatch.GetTimestamp();
        double enumerationMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
        long scheduleStart = Stopwatch.GetTimestamp();
        await Task.Delay(20, token).ConfigureAwait(false);
        double scheduledMs = Stopwatch.GetElapsedTime(scheduleStart).TotalMilliseconds;
        double delay = Math.Max(0, scheduledMs - 20);
        token.ThrowIfCancellationRequested();
        long workStart = Stopwatch.GetTimestamp();
        RustNativeCore.RunFixedWork();
        double workMs = Stopwatch.GetElapsedTime(workStart).TotalMilliseconds;
        // Exclude first-call interop and instruction-cache warm-up from A/B/A evidence.
        if (!_fixedWorkWarmed)
        {
            _fixedWorkWarmed = true;
            valid = false;
            reason = "Fixed-work measurement requires warm-up";
        }
        if (ProbeTimingEnabled)
            LogService.Info("power", $"AI_PROBE_PHASE_TIMING enumerationMs={enumerationMs:0.000} " +
                $"scheduleMs={scheduledMs:0.000} fixedWorkMs={workMs:0.000}");
        // A foreground switch while the 20ms scheduler/fixed-work probe
        // executes invalidates the sample, including same-PID HWND changes.
        var foregroundAfterProbe = ForegroundProcessProbe.GetWindowIdentity();
        bool foregroundComparable = AiEppForegroundEvidencePolicy.IsComparable(
            foregroundBefore, foregroundAfterEnumeration, foregroundFound,
            foregroundName, foregroundAppCpu) &&
            AiEppForegroundEvidencePolicy.IsComparable(
                foregroundBefore, foregroundAfterProbe, foregroundFound,
                foregroundName, foregroundAppCpu);
        if (!foregroundComparable)
        {
            valid = false;
            reason = "Foreground process/window or CPU evidence changed";
        }
        string key = foregroundComparable
            ? AiEppForegroundEvidencePolicy.WorkloadKey(foregroundBefore, foregroundName)
            : string.Empty;
        var telemetry = AdaptivePowerRuntimeService.ReadStatus();
        double? temperature = null;
        if (telemetry is not null && RustNativeCore.TrySampleFreshTemperature(now.Ticks,
                telemetry.UpdatedUtc.Ticks, telemetry.TemperatureC.HasValue,
                telemetry.TemperatureC ?? double.NaN, out double freshTemperature))
            temperature = freshTemperature;
        return new(now, cpu, usedMb, delay, workMs, key, temperature, valid, reason,
            observedComponents, foregroundComparable ? foregroundAppCpu : double.NaN);
    }
}

