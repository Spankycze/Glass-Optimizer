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
    private readonly record struct AdaptiveProcessSnapshotEntry(
        int Id, string Name, ulong CpuTicks, bool CpuReadable,
        long WorkingSetBytes, int ThreadCount, bool WorkingSetReadable);

    private double? ReadCachedWorkingSetMiB(
        AdaptiveProcessSnapshotEntry process, bool refresh, bool sameProcessCpuHistory,
        ref int nativeReads, ref int cacheHits)
    {
        int pid = process.Id;
        if (refresh)
        {
            double? value = process.WorkingSetReadable && process.WorkingSetBytes >= 0
                ? Math.Round(process.WorkingSetBytes / 1048576d, 2)
                : null;
            nativeReads++;
            if (_workingSetByPid.Count < 8)
                _workingSetByPid[pid] = value;
            return value;
        }
        if (sameProcessCpuHistory &&
            _workingSetByPid.TryGetValue(pid, out double? cached))
        {
            cacheHits++;
            return cached;
        }
        // A new PID or reset CPU counter must not inherit stale cached RAM.
        return null;
    }

    private ProcessLoadSample SampleProcessLoad(CancellationToken token, int foregroundPid)
    {
        token.ThrowIfCancellationRequested();
        DateTime now = DateTime.UtcNow;
        // TickAsync is serialized by _tickGate and has already validated
        // snapshot age, foreground PID, and HWND. Never reuse again here:
        // a changed HWND with the same PID would otherwise be invisible.
        bool metricDue = now - _lastProcessSampleMetricUtc >= TimeSpan.FromMinutes(1);
        long cpuBeforeTicks = -1;
        if (metricDue)
        {
            cpuBeforeTicks = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuBefore)
                ? nativeCpuBefore.Ticks
                : -1;
        }
        long sampleStart = Stopwatch.GetTimestamp();
        long allocatedAtStart = GC.GetAllocatedBytesForCurrentThread();
        bool refreshWorkingSet = AiWorkingSetSamplingPolicy.ShouldRefresh(
            _lastWorkingSetReadUtc, now);
        if (refreshWorkingSet)
            _workingSetByPid.Clear();
        int nativeWorkingSetReads = 0, cachedWorkingSetReads = 0;
        // Match the active window against the native snapshot already needed
        // for game detection and CPU deltas. Avoid extra per-process opens.
        string foregroundFromSnapshot = string.Empty;
        bool foregroundFound = false;
        bool foregroundCpuComparable = false;
        // CPU deltas use monotonic Stopwatch time; NTP/manual Windows clock changes
        // must not inflate process percentages or affect AI workload decisions.
        bool comparableCpuWindow = AiAdaptiveProcessScanPolicy.CpuWindowComparable(
            _previousProcessSampleTimestamp, sampleStart, Stopwatch.Frequency);
        double elapsed = AiAdaptiveProcessScanPolicy.CpuWindowSeconds(
            _previousProcessSampleTimestamp, sampleStart, Stopwatch.Frequency);
        int logical = Math.Max(1, Environment.ProcessorCount);
        _cpuDeniedCache.BeginCycle(now);
        int nativeCpuReadAttempts = 0;
        int processCount = 0;
        int comparableCpuCounters = 0;
        int invalidCpuCounterDeltas = 0;
        // PID/name cache is refreshed in full every fourth scan. Newly seen
        // PIDs and CPU-counter resets always fetch their name immediately.
        bool refreshProcessNames = (++_processNameRefreshCycle & 3) == 0;
        int reusedProcessNames = 0;
        int nativeProcessNames = 0;
        double totalCpuSeconds = 0;
        double topCpuSeconds = 0;
        double oneDriveCpuSeconds = 0;
        double dropboxCpuSeconds = 0;
        double epicCpuSeconds = 0;
        double qbtCpuSeconds = 0;
        double searchIndexerCpuSeconds = 0;
        double searchProtocolCpuSeconds = 0;
        double searchFilterCpuSeconds = 0;
        // Unknown CPU counter evidence must not masquerade as measured 0%.
        bool oneDriveCpuComparable = false, dropboxCpuComparable = false;
        bool epicCpuComparable = false;
        bool qbtCpuComparable = false;
        bool searchIndexerCpuComparable = false, searchProtocolCpuComparable = false;
        bool searchFilterCpuComparable = false;
        int oneDriveInstanceCount = 0;
        int dropboxInstanceCount = 0;
        int epicInstanceCount = 0;
        int qbtInstanceCount = 0;
        int qbtPid = 0;
        int searchIndexerInstanceCount = 0;
        int searchProtocolInstanceCount = 0;
        int searchFilterInstanceCount = 0;
        int oneDrivePid = 0, dropboxPid = 0;
        int epicPid = 0;
        int searchIndexerPid = 0, searchProtocolPid = 0, searchFilterPid = 0;
        // Hold native records only for unique allowlisted instances after the
        // enumeration has established their counts.
        AdaptiveProcessSnapshotEntry? oneDriveMemoryTarget = null, dropboxMemoryTarget = null;
        AdaptiveProcessSnapshotEntry? epicMemoryTarget = null;
        AdaptiveProcessSnapshotEntry? qbtMemoryTarget = null;
        AdaptiveProcessSnapshotEntry? searchIndexerMemoryTarget = null;
        AdaptiveProcessSnapshotEntry? searchProtocolMemoryTarget = null, searchFilterMemoryTarget = null;
        bool oneDriveMemoryReusable = false, dropboxMemoryReusable = false;
        bool epicMemoryReusable = false;
        bool qbtMemoryReusable = false;
        bool searchIndexerMemoryReusable = false;
        bool searchProtocolMemoryReusable = false, searchFilterMemoryReusable = false;
        int duplicateWorkingSetCandidates = 0;
        int processThreadCount = 0;
        double? oneDriveWorkingSetMiB = null, dropboxWorkingSetMiB = null;
        double? epicWorkingSetMiB = null;
        double? qbtWorkingSetMiB = null;
        double? searchIndexerWorkingSetMiB = null;
        double? searchProtocolWorkingSetMiB = null, searchFilterWorkingSetMiB = null;
        string topProcess = string.Empty;
        bool gameActive = false;

        RustNativeCore.AdaptiveProcessLoadSummary? nativeSummary = null;
        if (_processCpuHistory.TryBeginLoadSummary(
                comparableCpuWindow, refreshProcessNames, foregroundPid, elapsed, logical,
                out var reducedSummary))
            nativeSummary = reducedSummary;

        if (nativeSummary is { } loadSummary)
        {
            (foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, oneDriveCpuComparable, dropboxCpuComparable, epicCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, epicPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, duplicateWorkingSetCandidates, processThreadCount, topProcess, gameActive, var earlyResult) = SampleFromNativeSummary(foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, oneDriveCpuComparable, dropboxCpuComparable, epicCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, epicPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, duplicateWorkingSetCandidates, processThreadCount, topProcess, gameActive, loadSummary);
            if (earlyResult != null) return earlyResult;
        }
        else
        {
            (foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, totalCpuSeconds, topCpuSeconds, oneDriveCpuSeconds, dropboxCpuSeconds, qbtCpuSeconds, searchIndexerCpuSeconds, searchProtocolCpuSeconds, searchFilterCpuSeconds, oneDriveCpuComparable, dropboxCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, processThreadCount, topProcess, gameActive, var earlyResult) = SampleFallbackProcessLoad(token, foregroundPid, sampleStart, foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, comparableCpuWindow, elapsed, logical, refreshProcessNames, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, totalCpuSeconds, topCpuSeconds, oneDriveCpuSeconds, dropboxCpuSeconds, epicCpuSeconds, qbtCpuSeconds, searchIndexerCpuSeconds, searchProtocolCpuSeconds, searchFilterCpuSeconds, oneDriveCpuComparable, dropboxCpuComparable, epicCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, epicPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, processThreadCount, topProcess, gameActive);
            if (earlyResult != null) return earlyResult;
        }

        (nativeWorkingSetReads, cachedWorkingSetReads, duplicateWorkingSetCandidates, oneDriveWorkingSetMiB, dropboxWorkingSetMiB, qbtWorkingSetMiB, searchIndexerWorkingSetMiB, searchProtocolWorkingSetMiB, searchFilterWorkingSetMiB) = ReadWorkingSetSamples(token, refreshWorkingSet, nativeWorkingSetReads, cachedWorkingSetReads, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, duplicateWorkingSetCandidates, oneDriveWorkingSetMiB, dropboxWorkingSetMiB, epicWorkingSetMiB, qbtWorkingSetMiB, searchIndexerWorkingSetMiB, searchProtocolWorkingSetMiB, searchFilterWorkingSetMiB);
        token.ThrowIfCancellationRequested();
        if (!_processCpuHistory.Commit())
        {
            _processCpuHistory.Reset();
            _workingSetByPid.Clear();
            _lastWorkingSetReadUtc = DateTime.MinValue;
            _previousProcessSampleTimestamp = sampleStart;
            _lastProcessSampleUtc = default;
            _cachedProcessSample = new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
            return new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
        }
        if (refreshWorkingSet)
            _lastWorkingSetReadUtc = now;
        _previousProcessSampleTimestamp = sampleStart;

        double totalPercent = Math.Clamp(
            totalCpuSeconds / elapsed * 100d / logical,
            0d,
            100d);

        double topPercent = Math.Clamp(
            topCpuSeconds / elapsed * 100d / logical,
            0d,
            100d);

        // Do not perform a second managed PID lookup when the batch cannot
        // identify the foreground process; unknown is safer than mixed data.
        string foregroundProcess = foregroundFound ? foregroundFromSnapshot : string.Empty;

        var summary = nativeSummary ?? default;
        _cachedProcessSample = new ProcessLoadSample(
            nativeSummary is not null ? summary.TotalPercent : totalPercent,
            topProcess,
            nativeSummary is not null ? summary.TopPercent : topPercent,
            foregroundProcess,
            gameActive,
            nativeSummary is not null
                ? summary.OneDrive.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    oneDriveInstanceCount, oneDriveCpuComparable, oneDriveCpuSeconds, elapsed, logical),
            nativeSummary is not null
                ? summary.Dropbox.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    dropboxInstanceCount, dropboxCpuComparable, dropboxCpuSeconds, elapsed, logical),
            oneDriveInstanceCount,
            dropboxInstanceCount,
            nativeSummary is not null
                ? summary.SearchIndexer.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    searchIndexerInstanceCount, searchIndexerCpuComparable, searchIndexerCpuSeconds, elapsed, logical),
            nativeSummary is not null
                ? summary.SearchProtocolHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    searchProtocolInstanceCount, searchProtocolCpuComparable, searchProtocolCpuSeconds, elapsed, logical),
            nativeSummary is not null
                ? summary.SearchFilterHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    searchFilterInstanceCount, searchFilterCpuComparable, searchFilterCpuSeconds, elapsed, logical),
            searchIndexerInstanceCount,
            searchProtocolInstanceCount,
            searchFilterInstanceCount,
            foregroundPid,
            oneDriveInstanceCount == 1 ? oneDrivePid : 0,
            dropboxInstanceCount == 1 ? dropboxPid : 0,
            searchIndexerInstanceCount == 1 ? searchIndexerPid : 0,
            searchProtocolInstanceCount == 1 ? searchProtocolPid : 0,
            searchFilterInstanceCount == 1 ? searchFilterPid : 0,
            oneDriveInstanceCount == 1 ? oneDriveWorkingSetMiB : null,
            dropboxInstanceCount == 1 ? dropboxWorkingSetMiB : null,
            searchIndexerInstanceCount == 1 ? searchIndexerWorkingSetMiB : null,
            searchProtocolInstanceCount == 1 ? searchProtocolWorkingSetMiB : null,
            searchFilterInstanceCount == 1 ? searchFilterWorkingSetMiB : null,
            _lastWorkingSetReadUtc,
            nativeSummary?.HasRepresentativeCpuCoverage ??
                AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                    comparableCpuCounters, processCount, foregroundCpuComparable),
            nativeSummary is not null
                ? summary.QBittorrent.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    qbtInstanceCount, qbtCpuComparable, qbtCpuSeconds, elapsed, logical),
            qbtInstanceCount,
            qbtInstanceCount == 1 ? qbtPid : 0,
            qbtInstanceCount == 1 ? qbtWorkingSetMiB : null);
        // A baseline-only scan still updates process identities, but must not
        // authorize A/B/A trials, priority mutations, or repeated workload votes.
        _lastProcessSampleUtc = comparableCpuWindow && comparableCpuCounters > 0
            ? now : default;
        ReportProcessSampleMetrics(now, metricDue, cpuBeforeTicks, sampleStart, allocatedAtStart, refreshWorkingSet, nativeWorkingSetReads, cachedWorkingSetReads, foregroundFound, foregroundCpuComparable, comparableCpuWindow, elapsed, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, duplicateWorkingSetCandidates, processThreadCount, totalPercent);
        return _cachedProcessSample;
    }
}
