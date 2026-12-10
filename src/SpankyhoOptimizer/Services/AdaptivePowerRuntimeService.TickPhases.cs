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

    private (string, bool, bool, int, int, int, int, int, int, bool, bool, bool, bool, bool, bool, bool, int, int, int, int, int, int, int, int, int, int, int, int, int, int, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, bool, bool, bool, bool, bool, bool, bool, int, int, string, bool, ProcessLoadSample?) SampleFromNativeSummary(string foregroundFromSnapshot, bool foregroundFound, bool foregroundCpuComparable, int reusedProcessNames, int nativeProcessNames, int nativeCpuReadAttempts, int processCount, int comparableCpuCounters, int invalidCpuCounterDeltas, bool oneDriveCpuComparable, bool dropboxCpuComparable, bool epicCpuComparable, bool qbtCpuComparable, bool searchIndexerCpuComparable, bool searchProtocolCpuComparable, bool searchFilterCpuComparable, int oneDriveInstanceCount, int dropboxInstanceCount, int epicInstanceCount, int qbtInstanceCount, int qbtPid, int searchIndexerInstanceCount, int searchProtocolInstanceCount, int searchFilterInstanceCount, int oneDrivePid, int dropboxPid, int epicPid, int searchIndexerPid, int searchProtocolPid, int searchFilterPid, AdaptiveProcessSnapshotEntry? oneDriveMemoryTarget, AdaptiveProcessSnapshotEntry? dropboxMemoryTarget, AdaptiveProcessSnapshotEntry? epicMemoryTarget, AdaptiveProcessSnapshotEntry? qbtMemoryTarget, AdaptiveProcessSnapshotEntry? searchIndexerMemoryTarget, AdaptiveProcessSnapshotEntry? searchProtocolMemoryTarget, AdaptiveProcessSnapshotEntry? searchFilterMemoryTarget, bool oneDriveMemoryReusable, bool dropboxMemoryReusable, bool epicMemoryReusable, bool qbtMemoryReusable, bool searchIndexerMemoryReusable, bool searchProtocolMemoryReusable, bool searchFilterMemoryReusable, int duplicateWorkingSetCandidates, int processThreadCount, string topProcess, bool gameActive, RustNativeCore.AdaptiveProcessLoadSummary loadSummary)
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
        return (foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, oneDriveCpuComparable, dropboxCpuComparable, epicCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, epicPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, duplicateWorkingSetCandidates, processThreadCount, topProcess, gameActive, null);
    }

    private (string, bool, bool, int, int, int, int, int, int, double, double, double, double, double, double, double, double, bool, bool, bool, bool, bool, bool, int, int, int, int, int, int, int, int, int, int, int, int, int, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, bool, bool, bool, bool, bool, bool, bool, int, string, bool, ProcessLoadSample?) SampleFallbackProcessLoad(CancellationToken token, int foregroundPid, long sampleStart, string foregroundFromSnapshot, bool foregroundFound, bool foregroundCpuComparable, bool comparableCpuWindow, double elapsed, int logical, bool refreshProcessNames, int reusedProcessNames, int nativeProcessNames, int nativeCpuReadAttempts, int processCount, int comparableCpuCounters, int invalidCpuCounterDeltas, double totalCpuSeconds, double topCpuSeconds, double oneDriveCpuSeconds, double dropboxCpuSeconds, double epicCpuSeconds, double qbtCpuSeconds, double searchIndexerCpuSeconds, double searchProtocolCpuSeconds, double searchFilterCpuSeconds, bool oneDriveCpuComparable, bool dropboxCpuComparable, bool epicCpuComparable, bool qbtCpuComparable, bool searchIndexerCpuComparable, bool searchProtocolCpuComparable, bool searchFilterCpuComparable, int oneDriveInstanceCount, int dropboxInstanceCount, int epicInstanceCount, int qbtInstanceCount, int qbtPid, int searchIndexerInstanceCount, int searchProtocolInstanceCount, int searchFilterInstanceCount, int oneDrivePid, int dropboxPid, int epicPid, int searchIndexerPid, int searchProtocolPid, int searchFilterPid, AdaptiveProcessSnapshotEntry? oneDriveMemoryTarget, AdaptiveProcessSnapshotEntry? dropboxMemoryTarget, AdaptiveProcessSnapshotEntry? epicMemoryTarget, AdaptiveProcessSnapshotEntry? qbtMemoryTarget, AdaptiveProcessSnapshotEntry? searchIndexerMemoryTarget, AdaptiveProcessSnapshotEntry? searchProtocolMemoryTarget, AdaptiveProcessSnapshotEntry? searchFilterMemoryTarget, bool oneDriveMemoryReusable, bool dropboxMemoryReusable, bool epicMemoryReusable, bool qbtMemoryReusable, bool searchIndexerMemoryReusable, bool searchProtocolMemoryReusable, bool searchFilterMemoryReusable, int processThreadCount, string topProcess, bool gameActive)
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
            return (foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, totalCpuSeconds, topCpuSeconds, oneDriveCpuSeconds, dropboxCpuSeconds, qbtCpuSeconds, searchIndexerCpuSeconds, searchProtocolCpuSeconds, searchFilterCpuSeconds, oneDriveCpuComparable, dropboxCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, processThreadCount, topProcess, gameActive, new ProcessLoadSample(0, string.Empty, 0, string.Empty, false));
        }
        IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow> processes = nativeSnapshot;
        processCount = processes.Count;
        nativeCpuReadAttempts = processCount;
        return SampleFallbackScanPhase(token, foregroundPid, sampleStart, foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, comparableCpuWindow, elapsed, logical, refreshProcessNames, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, totalCpuSeconds, topCpuSeconds, oneDriveCpuSeconds, dropboxCpuSeconds, epicCpuSeconds, qbtCpuSeconds, searchIndexerCpuSeconds, searchProtocolCpuSeconds, searchFilterCpuSeconds, oneDriveCpuComparable, dropboxCpuComparable, epicCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, epicPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, processThreadCount, topProcess, gameActive, processes);
    }
}

