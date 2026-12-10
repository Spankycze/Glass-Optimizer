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

    private (string, bool, bool, int, int, int, int, int, int, double, double, double, double, double, double, double, double, bool, bool, bool, bool, bool, bool, int, int, int, int, int, int, int, int, int, int, int, int, int, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, AdaptiveProcessSnapshotEntry?, bool, bool, bool, bool, bool, bool, bool, int, string, bool, ProcessLoadSample?) SampleFallbackScanPhase(CancellationToken token, int foregroundPid, long sampleStart, string foregroundFromSnapshot, bool foregroundFound, bool foregroundCpuComparable, bool comparableCpuWindow, double elapsed, int logical, bool refreshProcessNames, int reusedProcessNames, int nativeProcessNames, int nativeCpuReadAttempts, int processCount, int comparableCpuCounters, int invalidCpuCounterDeltas, double totalCpuSeconds, double topCpuSeconds, double oneDriveCpuSeconds, double dropboxCpuSeconds, double epicCpuSeconds, double qbtCpuSeconds, double searchIndexerCpuSeconds, double searchProtocolCpuSeconds, double searchFilterCpuSeconds, bool oneDriveCpuComparable, bool dropboxCpuComparable, bool epicCpuComparable, bool qbtCpuComparable, bool searchIndexerCpuComparable, bool searchProtocolCpuComparable, bool searchFilterCpuComparable, int oneDriveInstanceCount, int dropboxInstanceCount, int epicInstanceCount, int qbtInstanceCount, int qbtPid, int searchIndexerInstanceCount, int searchProtocolInstanceCount, int searchFilterInstanceCount, int oneDrivePid, int dropboxPid, int epicPid, int searchIndexerPid, int searchProtocolPid, int searchFilterPid, AdaptiveProcessSnapshotEntry? oneDriveMemoryTarget, AdaptiveProcessSnapshotEntry? dropboxMemoryTarget, AdaptiveProcessSnapshotEntry? epicMemoryTarget, AdaptiveProcessSnapshotEntry? qbtMemoryTarget, AdaptiveProcessSnapshotEntry? searchIndexerMemoryTarget, AdaptiveProcessSnapshotEntry? searchProtocolMemoryTarget, AdaptiveProcessSnapshotEntry? searchFilterMemoryTarget, bool oneDriveMemoryReusable, bool dropboxMemoryReusable, bool epicMemoryReusable, bool qbtMemoryReusable, bool searchIndexerMemoryReusable, bool searchProtocolMemoryReusable, bool searchFilterMemoryReusable, int processThreadCount, string topProcess, bool gameActive, IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow> processes)
    {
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
        return (foregroundFromSnapshot, foregroundFound, foregroundCpuComparable, reusedProcessNames, nativeProcessNames, nativeCpuReadAttempts, processCount, comparableCpuCounters, invalidCpuCounterDeltas, totalCpuSeconds, topCpuSeconds, oneDriveCpuSeconds, dropboxCpuSeconds, qbtCpuSeconds, searchIndexerCpuSeconds, searchProtocolCpuSeconds, searchFilterCpuSeconds, oneDriveCpuComparable, dropboxCpuComparable, qbtCpuComparable, searchIndexerCpuComparable, searchProtocolCpuComparable, searchFilterCpuComparable, oneDriveInstanceCount, dropboxInstanceCount, epicInstanceCount, qbtInstanceCount, qbtPid, searchIndexerInstanceCount, searchProtocolInstanceCount, searchFilterInstanceCount, oneDrivePid, dropboxPid, searchIndexerPid, searchProtocolPid, searchFilterPid, oneDriveMemoryTarget, dropboxMemoryTarget, epicMemoryTarget, qbtMemoryTarget, searchIndexerMemoryTarget, searchProtocolMemoryTarget, searchFilterMemoryTarget, oneDriveMemoryReusable, dropboxMemoryReusable, epicMemoryReusable, qbtMemoryReusable, searchIndexerMemoryReusable, searchProtocolMemoryReusable, searchFilterMemoryReusable, processThreadCount, topProcess, gameActive, null);
    }
}

