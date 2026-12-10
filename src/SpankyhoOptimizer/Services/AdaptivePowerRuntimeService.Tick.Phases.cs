using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{


    private ProcessLoadSample? SampleProcessLoadScanPhase(SampleProcessLoadState state, CancellationToken token, int foregroundPid)
    {
        token.ThrowIfCancellationRequested();
        state.Now = DateTime.UtcNow;
        // TickAsync is serialized by _tickGate and has already validated
        // snapshot age, foreground PID, and HWND. Never reuse again here:
        // a changed HWND with the same PID would otherwise be invisible.
        state.MetricDue = state.Now - _lastProcessSampleMetricUtc >= TimeSpan.FromMinutes(1);
        state.CpuBeforeTicks = -1;
        if (state.MetricDue)
        {
            state.CpuBeforeTicks = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuBefore)
                ? nativeCpuBefore.Ticks
                : -1;
        }
        state.SampleStart = Stopwatch.GetTimestamp();
        state.AllocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
        state.RefreshWorkingSet = AiWorkingSetSamplingPolicy.ShouldRefresh(
            _lastWorkingSetReadUtc, state.Now);
        if (state.RefreshWorkingSet)
            _workingSetByPid.Clear();
        // Match the active window against the native snapshot already needed
        // for game detection and CPU deltas. Avoid extra per-process opens.
        // CPU deltas use monotonic Stopwatch time; NTP/manual Windows clock changes
        // must not inflate process percentages or affect AI workload decisions.
        state.ComparableCpuWindow = AiAdaptiveProcessScanPolicy.CpuWindowComparable(
            _previousProcessSampleTimestamp, state.SampleStart, Stopwatch.Frequency);
        state.Elapsed = AiAdaptiveProcessScanPolicy.CpuWindowSeconds(
            _previousProcessSampleTimestamp, state.SampleStart, Stopwatch.Frequency);
        state.Logical = Math.Max(1, Environment.ProcessorCount);
        _cpuDeniedCache.BeginCycle(state.Now);
        // PID/name cache is refreshed in full every fourth scan. Newly seen
        // PIDs and CPU-counter resets always fetch their name immediately.
        state.RefreshProcessNames = (++_processNameRefreshCycle & 3) == 0;
        // Unknown CPU counter evidence must not masquerade as measured 0%.
        // Hold native records only for unique allowlisted instances after the
        // enumeration has established their counts.

        if (_processCpuHistory.TryBeginLoadSummary(
                state.ComparableCpuWindow, state.RefreshProcessNames, foregroundPid, state.Elapsed, state.Logical,
                out var reducedSummary))
            state.NativeSummary = reducedSummary;

        if (state.NativeSummary is { } loadSummary)
        {
            (state.ForegroundFromSnapshot, state.ForegroundFound, state.ForegroundCpuComparable, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.OneDriveCpuComparable, state.DropboxCpuComparable, state.EpicCpuComparable, state.QbtCpuComparable, state.SearchIndexerCpuComparable, state.SearchProtocolCpuComparable, state.SearchFilterCpuComparable, state.OneDriveInstanceCount, state.DropboxInstanceCount, state.EpicInstanceCount, state.QbtInstanceCount, state.QbtPid, state.SearchIndexerInstanceCount, state.SearchProtocolInstanceCount, state.SearchFilterInstanceCount, state.OneDrivePid, state.DropboxPid, state.EpicPid, state.SearchIndexerPid, state.SearchProtocolPid, state.SearchFilterPid, state.OneDriveMemoryTarget, state.DropboxMemoryTarget, state.EpicMemoryTarget, state.QbtMemoryTarget, state.SearchIndexerMemoryTarget, state.SearchProtocolMemoryTarget, state.SearchFilterMemoryTarget, state.OneDriveMemoryReusable, state.DropboxMemoryReusable, state.EpicMemoryReusable, state.QbtMemoryReusable, state.SearchIndexerMemoryReusable, state.SearchProtocolMemoryReusable, state.SearchFilterMemoryReusable, state.DuplicateWorkingSetCandidates, state.ProcessThreadCount, state.TopProcess, state.GameActive, var earlyResult) = SampleFromNativeSummary(state.ForegroundFromSnapshot, state.ForegroundFound, state.ForegroundCpuComparable, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.OneDriveCpuComparable, state.DropboxCpuComparable, state.EpicCpuComparable, state.QbtCpuComparable, state.SearchIndexerCpuComparable, state.SearchProtocolCpuComparable, state.SearchFilterCpuComparable, state.OneDriveInstanceCount, state.DropboxInstanceCount, state.EpicInstanceCount, state.QbtInstanceCount, state.QbtPid, state.SearchIndexerInstanceCount, state.SearchProtocolInstanceCount, state.SearchFilterInstanceCount, state.OneDrivePid, state.DropboxPid, state.EpicPid, state.SearchIndexerPid, state.SearchProtocolPid, state.SearchFilterPid, state.OneDriveMemoryTarget, state.DropboxMemoryTarget, state.EpicMemoryTarget, state.QbtMemoryTarget, state.SearchIndexerMemoryTarget, state.SearchProtocolMemoryTarget, state.SearchFilterMemoryTarget, state.OneDriveMemoryReusable, state.DropboxMemoryReusable, state.EpicMemoryReusable, state.QbtMemoryReusable, state.SearchIndexerMemoryReusable, state.SearchProtocolMemoryReusable, state.SearchFilterMemoryReusable, state.DuplicateWorkingSetCandidates, state.ProcessThreadCount, state.TopProcess, state.GameActive, loadSummary);
            if (earlyResult != null) return earlyResult;
        }
        else
        {
            (state.ForegroundFromSnapshot, state.ForegroundFound, state.ForegroundCpuComparable, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.TotalCpuSeconds, state.TopCpuSeconds, state.OneDriveCpuSeconds, state.DropboxCpuSeconds, state.QbtCpuSeconds, state.SearchIndexerCpuSeconds, state.SearchProtocolCpuSeconds, state.SearchFilterCpuSeconds, state.OneDriveCpuComparable, state.DropboxCpuComparable, state.QbtCpuComparable, state.SearchIndexerCpuComparable, state.SearchProtocolCpuComparable, state.SearchFilterCpuComparable, state.OneDriveInstanceCount, state.DropboxInstanceCount, state.EpicInstanceCount, state.QbtInstanceCount, state.QbtPid, state.SearchIndexerInstanceCount, state.SearchProtocolInstanceCount, state.SearchFilterInstanceCount, state.OneDrivePid, state.DropboxPid, state.SearchIndexerPid, state.SearchProtocolPid, state.SearchFilterPid, state.OneDriveMemoryTarget, state.DropboxMemoryTarget, state.EpicMemoryTarget, state.QbtMemoryTarget, state.SearchIndexerMemoryTarget, state.SearchProtocolMemoryTarget, state.SearchFilterMemoryTarget, state.OneDriveMemoryReusable, state.DropboxMemoryReusable, state.EpicMemoryReusable, state.QbtMemoryReusable, state.SearchIndexerMemoryReusable, state.SearchProtocolMemoryReusable, state.SearchFilterMemoryReusable, state.ProcessThreadCount, state.TopProcess, state.GameActive, var earlyResult) = SampleFallbackProcessLoad(token, foregroundPid, state.SampleStart, state.ForegroundFromSnapshot, state.ForegroundFound, state.ForegroundCpuComparable, state.ComparableCpuWindow, state.Elapsed, state.Logical, state.RefreshProcessNames, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.TotalCpuSeconds, state.TopCpuSeconds, state.OneDriveCpuSeconds, state.DropboxCpuSeconds, state.EpicCpuSeconds, state.QbtCpuSeconds, state.SearchIndexerCpuSeconds, state.SearchProtocolCpuSeconds, state.SearchFilterCpuSeconds, state.OneDriveCpuComparable, state.DropboxCpuComparable, state.EpicCpuComparable, state.QbtCpuComparable, state.SearchIndexerCpuComparable, state.SearchProtocolCpuComparable, state.SearchFilterCpuComparable, state.OneDriveInstanceCount, state.DropboxInstanceCount, state.EpicInstanceCount, state.QbtInstanceCount, state.QbtPid, state.SearchIndexerInstanceCount, state.SearchProtocolInstanceCount, state.SearchFilterInstanceCount, state.OneDrivePid, state.DropboxPid, state.EpicPid, state.SearchIndexerPid, state.SearchProtocolPid, state.SearchFilterPid, state.OneDriveMemoryTarget, state.DropboxMemoryTarget, state.EpicMemoryTarget, state.QbtMemoryTarget, state.SearchIndexerMemoryTarget, state.SearchProtocolMemoryTarget, state.SearchFilterMemoryTarget, state.OneDriveMemoryReusable, state.DropboxMemoryReusable, state.EpicMemoryReusable, state.QbtMemoryReusable, state.SearchIndexerMemoryReusable, state.SearchProtocolMemoryReusable, state.SearchFilterMemoryReusable, state.ProcessThreadCount, state.TopProcess, state.GameActive);
            if (earlyResult != null) return earlyResult;
        }
        return null;
    }

    private ProcessLoadSample SampleProcessLoadReportPhase(SampleProcessLoadState state, CancellationToken token, int foregroundPid)
    {
        (state.NativeWorkingSetReads, state.CachedWorkingSetReads, state.DuplicateWorkingSetCandidates, state.OneDriveWorkingSetMiB, state.DropboxWorkingSetMiB, state.QbtWorkingSetMiB, state.SearchIndexerWorkingSetMiB, state.SearchProtocolWorkingSetMiB, state.SearchFilterWorkingSetMiB) = ReadWorkingSetSamples(token, state.RefreshWorkingSet, state.NativeWorkingSetReads, state.CachedWorkingSetReads, state.OneDriveInstanceCount, state.DropboxInstanceCount, state.EpicInstanceCount, state.QbtInstanceCount, state.SearchIndexerInstanceCount, state.SearchProtocolInstanceCount, state.SearchFilterInstanceCount, state.OneDriveMemoryTarget, state.DropboxMemoryTarget, state.EpicMemoryTarget, state.QbtMemoryTarget, state.SearchIndexerMemoryTarget, state.SearchProtocolMemoryTarget, state.SearchFilterMemoryTarget, state.OneDriveMemoryReusable, state.DropboxMemoryReusable, state.EpicMemoryReusable, state.QbtMemoryReusable, state.SearchIndexerMemoryReusable, state.SearchProtocolMemoryReusable, state.SearchFilterMemoryReusable, state.DuplicateWorkingSetCandidates, state.OneDriveWorkingSetMiB, state.DropboxWorkingSetMiB, state.EpicWorkingSetMiB, state.QbtWorkingSetMiB, state.SearchIndexerWorkingSetMiB, state.SearchProtocolWorkingSetMiB, state.SearchFilterWorkingSetMiB);
        token.ThrowIfCancellationRequested();
        if (!_processCpuHistory.Commit())
        {
            _processCpuHistory.Reset();
            _workingSetByPid.Clear();
            _lastWorkingSetReadUtc = DateTime.MinValue;
            _previousProcessSampleTimestamp = state.SampleStart;
            _lastProcessSampleUtc = default;
            _cachedProcessSample = new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
            return new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
        }
        if (state.RefreshWorkingSet)
            _lastWorkingSetReadUtc = state.Now;
        _previousProcessSampleTimestamp = state.SampleStart;

        double totalPercent = Math.Clamp(
            state.TotalCpuSeconds / state.Elapsed * 100d / state.Logical,
            0d,
            100d);

        double topPercent = Math.Clamp(
            state.TopCpuSeconds / state.Elapsed * 100d / state.Logical,
            0d,
            100d);

        // Do not perform a second managed PID lookup when the batch cannot
        // identify the foreground process; unknown is safer than mixed data.
        string foregroundProcess = state.ForegroundFound ? state.ForegroundFromSnapshot : string.Empty;

        var summary = state.NativeSummary ?? default;
        return SampleProcessLoadReportPhasePhase(state, foregroundPid, totalPercent, topPercent, foregroundProcess, summary);
    }
}
