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
            processCount = loadSummary.ProcessCount;
            processThreadCount = loadSummary.ProcessThreadCount;
            nativeCpuReadAttempts = processCount;
            comparableCpuCounters = loadSummary.ComparableCpuCounters;
            invalidCpuCounterDeltas = loadSummary.InvalidCpuCounterDeltas;
            reusedProcessNames = loadSummary.ReusedProcessNames;
            nativeProcessNames = loadSummary.NativeProcessNames;
            foregroundFound = loadSummary.ForegroundFound;
            foregroundCpuComparable = loadSummary.ForegroundCpuComparable;
            foregroundFromSnapshot = loadSummary.ForegroundProcess;
            gameActive = loadSummary.GameActive;
            topProcess = loadSummary.TopProcess;
            duplicateWorkingSetCandidates = loadSummary.DuplicateWorkingSetCandidates;

            var oneDrive = loadSummary.OneDrive;
            oneDriveInstanceCount = oneDrive.Instances;
            oneDrivePid = oneDrive.ProcessId;
            oneDriveCpuComparable = oneDrive.CpuComparable;
            oneDriveMemoryTarget = oneDrive.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(oneDrive.ProcessId, "OneDrive", 0, false,
                    oneDrive.WorkingSetBytes, 0, oneDrive.WorkingSetReadable)
                : null;
            oneDriveMemoryReusable = oneDrive.CpuComparable;

            var dropbox = loadSummary.Dropbox;
            dropboxInstanceCount = dropbox.Instances;
            dropboxPid = dropbox.ProcessId;
            dropboxCpuComparable = dropbox.CpuComparable;
            dropboxMemoryTarget = dropbox.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(dropbox.ProcessId, "Dropbox", 0, false,
                    dropbox.WorkingSetBytes, 0, dropbox.WorkingSetReadable)
                : null;
            dropboxMemoryReusable = dropbox.CpuComparable;

            var epic = loadSummary.EpicGamesLauncher;
            epicInstanceCount = epic.Instances;
            epicPid = epic.ProcessId;
            epicCpuComparable = epic.CpuComparable;
            epicMemoryTarget = epic.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(epic.ProcessId, "EpicGamesLauncher", 0, false,
                    epic.WorkingSetBytes, 0, epic.WorkingSetReadable)
                : null;
            epicMemoryReusable = epic.CpuComparable;

            var qbt = loadSummary.QBittorrent;
            qbtInstanceCount = qbt.Instances;
            qbtPid = qbt.ProcessId;
            qbtCpuComparable = qbt.CpuComparable;
            qbtMemoryTarget = qbt.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(qbt.ProcessId, "qbittorrent", 0, false,
                    qbt.WorkingSetBytes, 0, qbt.WorkingSetReadable)
                : null;
            qbtMemoryReusable = qbt.CpuComparable;

            var searchIndexer = loadSummary.SearchIndexer;
            searchIndexerInstanceCount = searchIndexer.Instances;
            searchIndexerPid = searchIndexer.ProcessId;
            searchIndexerCpuComparable = searchIndexer.CpuComparable;
            searchIndexerMemoryTarget = searchIndexer.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(searchIndexer.ProcessId, "SearchIndexer", 0, false,
                    searchIndexer.WorkingSetBytes, 0, searchIndexer.WorkingSetReadable)
                : null;
            searchIndexerMemoryReusable = searchIndexer.CpuComparable;

            var searchProtocol = loadSummary.SearchProtocolHost;
            searchProtocolInstanceCount = searchProtocol.Instances;
            searchProtocolPid = searchProtocol.ProcessId;
            searchProtocolCpuComparable = searchProtocol.CpuComparable;
            searchProtocolMemoryTarget = searchProtocol.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(searchProtocol.ProcessId, "SearchProtocolHost", 0, false,
                    searchProtocol.WorkingSetBytes, 0, searchProtocol.WorkingSetReadable)
                : null;
            searchProtocolMemoryReusable = searchProtocol.CpuComparable;

            var searchFilter = loadSummary.SearchFilterHost;
            searchFilterInstanceCount = searchFilter.Instances;
            searchFilterPid = searchFilter.ProcessId;
            searchFilterCpuComparable = searchFilter.CpuComparable;
            searchFilterMemoryTarget = searchFilter.Instances == 1
                ? new AdaptiveProcessSnapshotEntry(searchFilter.ProcessId, "SearchFilterHost", 0, false,
                    searchFilter.WorkingSetBytes, 0, searchFilter.WorkingSetReadable)
                : null;
            searchFilterMemoryReusable = searchFilter.CpuComparable;
        }
        else
        {
            // One NativeCore batch supplies names, CPU counters and working sets.
            // Missing or malformed ABI data fails closed; never substitute a
            // partial managed process enumeration for workload evidence.
            IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow>? nativeSnapshot =
                _processCpuHistory.BeginSnapshot(comparableCpuWindow, refreshProcessNames, foregroundPid);
            if (nativeSnapshot is null)
            {
                // Invalidate all CPU evidence and the pending native generation.
                // An uncovered sample makes TickAsync reset its workload votes.
                _processCpuHistory.Reset();
                _workingSetByPid.Clear();
                _lastWorkingSetReadUtc = DateTime.MinValue;
                _previousProcessSampleTimestamp = sampleStart;
                _lastProcessSampleUtc = default;
                _cachedProcessSample = new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
                return new ProcessLoadSample(0, string.Empty, 0, string.Empty, false);
            }
            IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow> processes = nativeSnapshot;
            processCount = processes.Count;
            nativeCpuReadAttempts = processCount;
            foreach (var nativeProcess in processes)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var snapshotProcess = new AdaptiveProcessSnapshotEntry(
                        nativeProcess.Id, nativeProcess.Name, nativeProcess.CpuTicks,
                        nativeProcess.CpuReadable, nativeProcess.WorkingSetBytes, nativeProcess.ThreadCount,
                        nativeProcess.WorkingSetReadable);
                    int processId = snapshotProcess.Id;
                    processThreadCount = (int)Math.Min(int.MaxValue,
                        (long)processThreadCount + snapshotProcess.ThreadCount);
                    // NativeCore resolves previous CPU and safe name reuse during
                    // the same enumeration pass, without a second managed map.
                    bool previouslySeen = nativeProcess.PreviousCpuTicks >= 0;
                    TimeSpan previousCpu = previouslySeen
                        ? TimeSpan.FromTicks(nativeProcess.PreviousCpuTicks)
                        : default;
                    bool reuseName = nativeProcess.NameReused;
                    string name = nativeProcess.Name;
                    TimeSpan cpu = default;
                    // NativeCore already performed protected-process access in
                    // the batch. An unreadable counter remains UNKNOWN.
                    bool cpuKnown = snapshotProcess.CpuReadable;
                    if (cpuKnown)
                    {
                        ulong ticks = snapshotProcess.CpuTicks;
                        cpu = ticks <= (ulong)long.MaxValue
                            ? TimeSpan.FromTicks((long)ticks)
                            : default;
                        cpuKnown = ticks <= (ulong)long.MaxValue;
                    }
                    bool canReuseMemory = AiProcessCpuEvidencePolicy.HasComparableCounter(
                        cpuKnown, previouslySeen, previousCpu, cpu, elapsed, logical);
                    if (canReuseMemory)
                        comparableCpuCounters++;
                    else if (cpuKnown && previouslySeen)
                        invalidCpuCounterDeltas++;
                    if (reuseName) reusedProcessNames++;
                    else nativeProcessNames++;
                    if (foregroundPid != 0 && processId == foregroundPid)
                    {
                        foregroundFromSnapshot = name;
                        foregroundFound = true;
                        foregroundCpuComparable = canReuseMemory;
                    }
                    if (AiKnownGameProcessPolicy.IsKnownGame(name))
                        gameActive = true;
                    if (cpuKnown)
                        _processCpuHistory.Record(nativeProcess);
                    if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
                    {
                        oneDriveInstanceCount++;
                        oneDrivePid = processId;
                        oneDriveCpuComparable = canReuseMemory;
                        oneDriveMemoryTarget = oneDriveInstanceCount == 1 ? snapshotProcess : null;
                        oneDriveMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
                    {
                        dropboxInstanceCount++;
                        dropboxPid = processId;
                        dropboxCpuComparable = canReuseMemory;
                        dropboxMemoryTarget = dropboxInstanceCount == 1 ? snapshotProcess : null;
                        dropboxMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
                    {
                        epicInstanceCount++;
                        epicPid = processId;
                        epicCpuComparable = canReuseMemory;
                        epicMemoryTarget = epicInstanceCount == 1 ? snapshotProcess : null;
                        epicMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
                    {
                        qbtInstanceCount++;
                        qbtPid = processId;
                        qbtCpuComparable = canReuseMemory;
                        qbtMemoryTarget = qbtInstanceCount == 1 ? snapshotProcess : null;
                        qbtMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
                    {
                        searchIndexerInstanceCount++;
                        searchIndexerPid = processId;
                        searchIndexerCpuComparable = canReuseMemory;
                        searchIndexerMemoryTarget = searchIndexerInstanceCount == 1 ? snapshotProcess : null;
                        searchIndexerMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
                    {
                        searchProtocolInstanceCount++;
                        searchProtocolPid = processId;
                        searchProtocolCpuComparable = canReuseMemory;
                        searchProtocolMemoryTarget = searchProtocolInstanceCount == 1 ? snapshotProcess : null;
                        searchProtocolMemoryReusable = canReuseMemory;
                    }
                    else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
                    {
                        searchFilterInstanceCount++;
                        searchFilterPid = processId;
                        searchFilterCpuComparable = canReuseMemory;
                        searchFilterMemoryTarget = searchFilterInstanceCount == 1 ? snapshotProcess : null;
                        searchFilterMemoryReusable = canReuseMemory;
                    }

                    if (canReuseMemory)
                    {
                        double delta = (cpu - previousCpu).TotalSeconds;
                        if (delta > 0)
                        {
                            totalCpuSeconds += delta;
                            if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
                                oneDriveCpuSeconds += delta;
                            else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
                                dropboxCpuSeconds += delta;
                            else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
                                epicCpuSeconds += delta;
                            else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
                                qbtCpuSeconds += delta;
                            else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
                                searchIndexerCpuSeconds += delta;
                            else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
                                searchProtocolCpuSeconds += delta;
                            else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
                                searchFilterCpuSeconds += delta;
                            if (delta > topCpuSeconds)
                            {
                                topCpuSeconds = delta;
                                topProcess = name;
                            }
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or
                    System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException)
                {
                    // Native snapshot entries can disappear before later reads.
                }
            }
        }

        token.ThrowIfCancellationRequested();

        // No working-set query (not even cache access) for any name with
        // two or more instances: those samples are NEVER AI-eligible.
        duplicateWorkingSetCandidates =
            (oneDriveInstanceCount > 1 ? oneDriveInstanceCount : 0) +
            (dropboxInstanceCount > 1 ? dropboxInstanceCount : 0) +
            (epicInstanceCount > 1 ? epicInstanceCount : 0) +
            (qbtInstanceCount > 1 ? qbtInstanceCount : 0) +
            (searchIndexerInstanceCount > 1 ? searchIndexerInstanceCount : 0) +
            (searchProtocolInstanceCount > 1 ? searchProtocolInstanceCount : 0) +
            (searchFilterInstanceCount > 1 ? searchFilterInstanceCount : 0);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(oneDriveInstanceCount) &&
            oneDriveMemoryTarget is not null)
            oneDriveWorkingSetMiB = ReadCachedWorkingSetMiB(oneDriveMemoryTarget.Value,
                refreshWorkingSet, oneDriveMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(dropboxInstanceCount) &&
            dropboxMemoryTarget is not null)
            dropboxWorkingSetMiB = ReadCachedWorkingSetMiB(dropboxMemoryTarget.Value,
                refreshWorkingSet, dropboxMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(epicInstanceCount) &&
            epicMemoryTarget is not null)
            epicWorkingSetMiB = ReadCachedWorkingSetMiB(epicMemoryTarget.Value,
                refreshWorkingSet, epicMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(qbtInstanceCount) &&
            qbtMemoryTarget is not null)
            qbtWorkingSetMiB = ReadCachedWorkingSetMiB(qbtMemoryTarget.Value,
                refreshWorkingSet, qbtMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(searchIndexerInstanceCount) &&
            searchIndexerMemoryTarget is not null)
            searchIndexerWorkingSetMiB = ReadCachedWorkingSetMiB(searchIndexerMemoryTarget.Value,
                refreshWorkingSet, searchIndexerMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(searchProtocolInstanceCount) &&
            searchProtocolMemoryTarget is not null)
            searchProtocolWorkingSetMiB = ReadCachedWorkingSetMiB(searchProtocolMemoryTarget.Value,
                refreshWorkingSet, searchProtocolMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);
        if (AiWorkingSetSamplingPolicy.MayReadUniqueInstance(searchFilterInstanceCount) &&
            searchFilterMemoryTarget is not null)
            searchFilterWorkingSetMiB = ReadCachedWorkingSetMiB(searchFilterMemoryTarget.Value,
                refreshWorkingSet, searchFilterMemoryReusable,
                ref nativeWorkingSetReads, ref cachedWorkingSetReads);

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
        // Every successful native snapshot contributes once. Report one
        // bounded, allocation-free aggregate per minute; never add a timer.
        // Unlike a single arbitrary sample, maxMs reveals periodic stalls.
        double thisSampleMs = Stopwatch.GetElapsedTime(sampleStart).TotalMilliseconds;
        long thisSampleAllocatedB =
            GC.GetAllocatedBytesForCurrentThread() - allocatedAtStart;
        _sampleMetrics.Add(thisSampleMs, thisSampleAllocatedB, processCount, processThreadCount,
            nativeProcessNames, reusedProcessNames,
            nativeWorkingSetReads, cachedWorkingSetReads, refreshWorkingSet,
            duplicateWorkingSetCandidates,
            nativeCpuReadAttempts, _cpuDeniedCache.AccessDeniedThisCycle,
            _cpuDeniedCache.SuppressedThisCycle);
        if (metricDue)
        {
            _lastProcessSampleMetricUtc = now;
            AdaptiveProcessSampleMetricWindow.Snapshot minute =
                _sampleMetrics.TakeAndReset();
            int reusedSnapshots = _processSnapshotCacheReuses;
            _processSnapshotCacheReuses = 0;
            long currentCpuTicks = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCurrentCpu)
                ? nativeCurrentCpu.Ticks
                : -1;
            double cpuDuringThisSampleMs = TimeSpan.FromTicks(
                currentCpuTicks >= 0 && cpuBeforeTicks >= 0
                    ? Math.Max(0, currentCpuTicks - cpuBeforeTicks) : 0).TotalMilliseconds;
            double cpuSinceLastMetricMs = _lastMetricProcessCpuTicks < 0 || currentCpuTicks < 0
                ? -1
                : TimeSpan.FromTicks(
                    Math.Max(0, currentCpuTicks - _lastMetricProcessCpuTicks))
                    .TotalMilliseconds;
            _lastMetricProcessCpuTicks = currentCpuTicks;
            long processRamMiB = RustNativeCore.TryReadCurrentProcessWorkingSet(out long nativeWorkingSet)
                ? nativeWorkingSet / 1048576 : -1;
            int processHandles = RustNativeCore.TryReadCurrentProcessHandleCount(out int nativeHandles)
                ? nativeHandles : -1;
            string processRamText = processRamMiB >= 0 ? $"{processRamMiB} MiB" : "—";
            string processHandlesText = processHandles >= 0 ? processHandles.ToString() : "—";
            // Same already cached status, no extra service/file writes or
            // WinUI polling. Visible read-only metrics use the LAST minute
            // aggregate, never a fake single "average" sample.
            _lastSamplerSummary =
                $"Sběr procesů {minute.Scans}× (cache {reusedSnapshots}×): průměr {minute.MeanMs:0.##} ms, " +
                $"vlákna průměr {minute.MeanThreads:0.#}, max {minute.MaxThreads}; " +
                $"max {minute.MaxMs:0.##} ms; alokace průměr " +
                $"{minute.MeanAllocatedB / 1024:0.#} KiB, max " +
                $"{minute.MaxAllocatedB / 1024d:0.#} KiB; " +
                $"CPU procesu za interval " +
                $"{(cpuSinceLastMetricMs < 0 ? "—" : cpuSinceLastMetricMs.ToString("0.#") + " ms")}; " +
                $"RAM {processRamText}, handly {processHandlesText}; " +
                $"CPU okno {(comparableCpuWindow ? "ověřené" : "nový základ")}, " +
                $"pokrytí {( _cachedProcessSample.HasRepresentativeCpuCoverage ? "dostatečné" : "neúplné")}; " +
                $"CPU čtení {minute.NativeCpuReadAttempts}, " +
                $"odmítnuto {minute.CpuAccessDenied}, " +
                $"ušetřeno {minute.SuppressedDeniedCpuReads}";
            LogService.Info("performance",
                $"ADAPTIVE_PROCESS_SAMPLE scans={minute.Scans} reusedSnapshots={reusedSnapshots} " +
                $"avgMs={minute.MeanMs:0.###} minMs={minute.MinMs:0.###} " +
                $"maxMs={minute.MaxMs:0.###} ms={thisSampleMs:0.###} " +
                $"avgAllocatedB={minute.MeanAllocatedB:0.#} peakAllocatedB={minute.MaxAllocatedB} " +
                $"allocatedB={thisSampleAllocatedB} " +
                 $"avgProcesses={minute.MeanProcesses:0.#} peakProcesses={minute.MaxProcesses} " +
                 $"avgThreads={minute.MeanThreads:0.#} peakThreads={minute.MaxThreads} " +
                $"nameReuse={minute.ReusedNames} nativeNames={minute.NativeNameReads} " +
                $"workingSetNativeReads={minute.NativeWorkingSetReads} " +
                $"workingSetCacheHits={minute.WorkingSetCacheHits} " +
                $"workingSetRefreshes={minute.WorkingSetRefreshes} " +
                $"duplicateCandidatesSkipped={minute.DuplicateCandidatesSkipped} " +
                $"comparableCpuCounters={comparableCpuCounters} totalProcesses={processCount} " +
                $"foregroundCpuComparable={foregroundCpuComparable} " +
                $"representativeNativeCpu={_cachedProcessSample.HasRepresentativeCpuCoverage} " +
                $"invalidCpuDeltas={invalidCpuCounterDeltas} " +
                $"nativeCpuReads={minute.NativeCpuReadAttempts} " +
                $"nativeCpuAccessDenied={minute.CpuAccessDenied} " +
                $"nativeCpuDeniedSkipped={minute.SuppressedDeniedCpuReads} " +
                $"selfCpuDeltaMs={cpuDuringThisSampleMs:0.##} " +
                $"selfCpuIntervalMs={cpuSinceLastMetricMs:0.##} " +
                $"selfWorkingSetMiB={processRamMiB} " +
                 $"selfHandles={processHandles} " +
                $"foregroundSnapshot={foregroundFound} cpuWindowComparable={comparableCpuWindow} " +
                $"cpuWindowSeconds={elapsed:0.###} cpuPercent={totalPercent:0.0}");
        }
        return _cachedProcessSample;
    }
}
