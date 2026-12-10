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

    private sealed class SampleProcessLoadState
    {
        internal DateTime Now { get; set; }
        internal bool MetricDue { get; set; }
        internal long CpuBeforeTicks { get; set; }
        internal long SampleStart { get; set; }
        internal long AllocatedAtStart { get; set; }
        internal bool RefreshWorkingSet { get; set; }
        internal int NativeWorkingSetReads { get; set; }
        internal int CachedWorkingSetReads { get; set; }
        internal string ForegroundFromSnapshot { get; set; } = string.Empty;
        internal bool ForegroundFound { get; set; }
        internal bool ForegroundCpuComparable { get; set; }
        internal bool ComparableCpuWindow { get; set; }
        internal double Elapsed { get; set; }
        internal int Logical { get; set; }
        internal int NativeCpuReadAttempts { get; set; }
        internal int ProcessCount { get; set; }
        internal int ComparableCpuCounters { get; set; }
        internal int InvalidCpuCounterDeltas { get; set; }
        internal bool RefreshProcessNames { get; set; }
        internal int ReusedProcessNames { get; set; }
        internal int NativeProcessNames { get; set; }
        internal double TotalCpuSeconds { get; set; }
        internal double TopCpuSeconds { get; set; }
        internal double OneDriveCpuSeconds { get; set; }
        internal double DropboxCpuSeconds { get; set; }
        internal double EpicCpuSeconds { get; set; }
        internal double QbtCpuSeconds { get; set; }
        internal double SearchIndexerCpuSeconds { get; set; }
        internal double SearchProtocolCpuSeconds { get; set; }
        internal double SearchFilterCpuSeconds { get; set; }
        internal bool OneDriveCpuComparable { get; set; }
        internal bool DropboxCpuComparable { get; set; }
        internal bool EpicCpuComparable { get; set; }
        internal bool QbtCpuComparable { get; set; }
        internal bool SearchIndexerCpuComparable { get; set; }
        internal bool SearchProtocolCpuComparable { get; set; }
        internal bool SearchFilterCpuComparable { get; set; }
        internal int OneDriveInstanceCount { get; set; }
        internal int DropboxInstanceCount { get; set; }
        internal int EpicInstanceCount { get; set; }
        internal int QbtInstanceCount { get; set; }
        internal int QbtPid { get; set; }
        internal int SearchIndexerInstanceCount { get; set; }
        internal int SearchProtocolInstanceCount { get; set; }
        internal int SearchFilterInstanceCount { get; set; }
        internal int OneDrivePid { get; set; }
        internal int DropboxPid { get; set; }
        internal int EpicPid { get; set; }
        internal int SearchIndexerPid { get; set; }
        internal int SearchProtocolPid { get; set; }
        internal int SearchFilterPid { get; set; }
        internal AdaptiveProcessSnapshotEntry? OneDriveMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? DropboxMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? EpicMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? QbtMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? SearchIndexerMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? SearchProtocolMemoryTarget { get; set; }
        internal AdaptiveProcessSnapshotEntry? SearchFilterMemoryTarget { get; set; }
        internal bool OneDriveMemoryReusable { get; set; }
        internal bool DropboxMemoryReusable { get; set; }
        internal bool EpicMemoryReusable { get; set; }
        internal bool QbtMemoryReusable { get; set; }
        internal bool SearchIndexerMemoryReusable { get; set; }
        internal bool SearchProtocolMemoryReusable { get; set; }
        internal bool SearchFilterMemoryReusable { get; set; }
        internal int DuplicateWorkingSetCandidates { get; set; }
        internal int ProcessThreadCount { get; set; }
        internal double? OneDriveWorkingSetMiB { get; set; }
        internal double? DropboxWorkingSetMiB { get; set; }
        internal double? EpicWorkingSetMiB { get; set; }
        internal double? QbtWorkingSetMiB { get; set; }
        internal double? SearchIndexerWorkingSetMiB { get; set; }
        internal double? SearchProtocolWorkingSetMiB { get; set; }
        internal double? SearchFilterWorkingSetMiB { get; set; }
        internal string TopProcess { get; set; } = string.Empty;
        internal bool GameActive { get; set; }
        internal RustNativeCore.AdaptiveProcessLoadSummary? NativeSummary { get; set; }
    }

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
        _cachedProcessSample = new ProcessLoadSample(
            state.NativeSummary is not null ? summary.TotalPercent : totalPercent,
            state.TopProcess,
            state.NativeSummary is not null ? summary.TopPercent : topPercent,
            foregroundProcess,
            state.GameActive,
            state.NativeSummary is not null
                ? summary.OneDrive.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.OneDriveInstanceCount, state.OneDriveCpuComparable, state.OneDriveCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.Dropbox.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.DropboxInstanceCount, state.DropboxCpuComparable, state.DropboxCpuSeconds, state.Elapsed, state.Logical),
            state.OneDriveInstanceCount,
            state.DropboxInstanceCount,
            state.NativeSummary is not null
                ? summary.SearchIndexer.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchIndexerInstanceCount, state.SearchIndexerCpuComparable, state.SearchIndexerCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.SearchProtocolHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchProtocolInstanceCount, state.SearchProtocolCpuComparable, state.SearchProtocolCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.SearchFilterHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchFilterInstanceCount, state.SearchFilterCpuComparable, state.SearchFilterCpuSeconds, state.Elapsed, state.Logical),
            state.SearchIndexerInstanceCount,
            state.SearchProtocolInstanceCount,
            state.SearchFilterInstanceCount,
            foregroundPid,
            state.OneDriveInstanceCount == 1 ? state.OneDrivePid : 0,
            state.DropboxInstanceCount == 1 ? state.DropboxPid : 0,
            state.SearchIndexerInstanceCount == 1 ? state.SearchIndexerPid : 0,
            state.SearchProtocolInstanceCount == 1 ? state.SearchProtocolPid : 0,
            state.SearchFilterInstanceCount == 1 ? state.SearchFilterPid : 0,
            state.OneDriveInstanceCount == 1 ? state.OneDriveWorkingSetMiB : null,
            state.DropboxInstanceCount == 1 ? state.DropboxWorkingSetMiB : null,
            state.SearchIndexerInstanceCount == 1 ? state.SearchIndexerWorkingSetMiB : null,
            state.SearchProtocolInstanceCount == 1 ? state.SearchProtocolWorkingSetMiB : null,
            state.SearchFilterInstanceCount == 1 ? state.SearchFilterWorkingSetMiB : null,
            _lastWorkingSetReadUtc,
            state.NativeSummary?.HasRepresentativeCpuCoverage ??
                AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                    state.ComparableCpuCounters, state.ProcessCount, state.ForegroundCpuComparable),
            state.NativeSummary is not null
                ? summary.QBittorrent.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.QbtInstanceCount, state.QbtCpuComparable, state.QbtCpuSeconds, state.Elapsed, state.Logical),
            state.QbtInstanceCount,
            state.QbtInstanceCount == 1 ? state.QbtPid : 0,
            state.QbtInstanceCount == 1 ? state.QbtWorkingSetMiB : null);
        // A baseline-only scan still updates process identities, but must not
        // authorize A/B/A trials, priority mutations, or repeated workload votes.
        _lastProcessSampleUtc = state.ComparableCpuWindow && state.ComparableCpuCounters > 0
            ? state.Now : default;
        ReportProcessSampleMetrics(state.Now, state.MetricDue, state.CpuBeforeTicks, state.SampleStart, state.AllocatedAtStart, state.RefreshWorkingSet, state.NativeWorkingSetReads, state.CachedWorkingSetReads, state.ForegroundFound, state.ForegroundCpuComparable, state.ComparableCpuWindow, state.Elapsed, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.DuplicateWorkingSetCandidates, state.ProcessThreadCount, totalPercent);
        return _cachedProcessSample;
    }
}

