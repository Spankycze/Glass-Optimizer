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

    private (bool Handled, AiSystemPerformanceSample? EarlySample, bool Valid, string Reason, string ObservedComponents, (nint Handle, int ProcessId) ForegroundAfterEnumeration, double ForegroundAppCpu, bool ForegroundFound, string ForegroundName) SampleCoreEnumPhasePhase(
        CancellationToken token, DateTime now, double cpu, double usedMb, long elapsedTicks, (nint Handle, int ProcessId) foregroundBefore, bool foregroundFound, string foregroundName, double foregroundAppCpu, int processorCount, IReadOnlyList<RustNativeCore.ProcessCpuSnapshotRow> nativeSnapshot, bool warmed, bool nativeCpuReadable, bool nativeMemoryReadable, bool memoryValuesValid)
    {
        bool valid = false;
        string reason = string.Empty;
        _processAccumulator.Reset();
        _deniedCpuReads.BeginCycle(now);
        void ConsumeProcess(RustNativeCore.ProcessCpuSnapshotRow process)
        {
            if (_deniedCpuReads.ShouldSkip(process.Id, process.Name, foregroundBefore.ProcessId))
                return;
            if (!process.CpuReadable)
                return; // Unreadable evidence must remain UNKNOWN, not zero.
            var current = TimeSpan.FromTicks((long)Math.Min(process.CpuTicks, (ulong)long.MaxValue));
            _cpuHistory.Record(process);
            if (_cpuHistory.TryGetPrevious(process, out var before) && current > before)
            {
                double processCpu = RustNativeCore.ProcessCpu((current - before).Ticks, elapsedTicks, processorCount);
                _processAccumulator.Add(process.Id, process.Name, processCpu, IsObservedComponent(process.Name));
                if (foregroundFound &&
                    string.Equals(process.Name, foregroundName, StringComparison.OrdinalIgnoreCase))
                    foregroundAppCpu += processCpu;
            }
        }
        if (foregroundBefore.ProcessId > 0)
        {
            foreach (var process in nativeSnapshot)
            {
                if (process.Id != foregroundBefore.ProcessId) continue;
                foregroundName = process.Name;
                foregroundFound = !string.IsNullOrWhiteSpace(foregroundName);
                break;
            }
        }
        foreach (var process in nativeSnapshot)
        {
            token.ThrowIfCancellationRequested();
            ConsumeProcess(process);
            if (process.Id == foregroundBefore.ProcessId)
            {
                foregroundName = process.Name;
                foregroundFound = !string.IsNullOrWhiteSpace(foregroundName);
            }
        }
        if (!_cpuHistory.Commit())
        {
            return (true, new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty, null, false, "NativeCore process CPU history commit unavailable", _processAccumulator.GetObservedComponents(), double.NaN), valid, reason, string.Empty, foregroundBefore, foregroundAppCpu, foregroundFound, foregroundName);
        }
        var foregroundAfterEnumeration = ForegroundProcessProbe.GetWindowIdentity();
        string observedComponents = _processAccumulator.GetObservedComponents();
        int coverage = RustNativeCore.SampleCoverage(warmed, nativeCpuReadable, nativeMemoryReadable,
            memoryValuesValid, _processAccumulator.IsValid, cpu, _processAccumulator.TotalCpu);
        valid = coverage == 0;
        reason = RustNativeCore.TryAiReasonText(RustNativeCore.ReasonTableCoverage, coverage, out string coverageReason)
            ? coverageReason : AiSystemPerformancePolicy.AccumulatorUnavailable;
        // Invalid native evidence can never enter an A/B/A window. Avoid the
        // extra scheduler delay and synthetic CPU workload on these samples;
        // retain process-history commit above for the next valid reading.
        if (!valid)
            return (true, new(now, cpu, usedMb, double.NaN, double.NaN, string.Empty, null, false, reason, observedComponents, double.NaN), valid, reason, observedComponents, foregroundAfterEnumeration, foregroundAppCpu, foregroundFound, foregroundName);
        return (false, null, valid, reason, observedComponents, foregroundAfterEnumeration, foregroundAppCpu, foregroundFound, foregroundName);
    }
}

