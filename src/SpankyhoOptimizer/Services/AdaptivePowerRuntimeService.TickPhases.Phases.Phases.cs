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

    private sealed class SampleFallbackScanState
    {
        internal string ForegroundFromSnapshot { get; set; }
        internal bool ForegroundFound { get; set; }
        internal bool ForegroundCpuComparable { get; set; }
        internal int ReusedProcessNames { get; set; }
        internal int NativeProcessNames { get; set; }
        internal int NativeCpuReadAttempts { get; set; }
        internal int ProcessCount { get; set; }
        internal int ComparableCpuCounters { get; set; }
        internal int InvalidCpuCounterDeltas { get; set; }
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
        internal int ProcessThreadCount { get; set; }
        internal string TopProcess { get; set; }
        internal bool GameActive { get; set; }
        internal IReadOnlyList<RustNativeCore.AdaptiveProcessCpuSnapshotRow> Processes { get; set; }
    }

    private (AdaptiveProcessSnapshotEntry SnapshotProcess, int ProcessId, string Name, TimeSpan Cpu, bool CpuKnown, bool PreviouslySeen, bool CanReuseMemory, TimeSpan PreviousCpu) SampleFallbackProcessBasicPhase(
        SampleFallbackScanState scanState, RustNativeCore.AdaptiveProcessCpuSnapshotRow nativeProcess, CancellationToken token, int foregroundPid, double elapsed, int logical)
    {
        var snapshotProcess = new AdaptiveProcessSnapshotEntry(
            nativeProcess.Id, nativeProcess.Name, nativeProcess.CpuTicks,
            nativeProcess.CpuReadable, nativeProcess.WorkingSetBytes, nativeProcess.ThreadCount,
            nativeProcess.WorkingSetReadable);
        int processId = snapshotProcess.Id;
        scanState.ProcessThreadCount = (int)Math.Min(int.MaxValue,
            (long)scanState.ProcessThreadCount + snapshotProcess.ThreadCount);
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
            scanState.ComparableCpuCounters++;
        else if (cpuKnown && previouslySeen)
            scanState.InvalidCpuCounterDeltas++;
        if (reuseName) scanState.ReusedProcessNames++;
        else scanState.NativeProcessNames++;
        if (foregroundPid != 0 && processId == foregroundPid)
        {
            scanState.ForegroundFromSnapshot = name;
            scanState.ForegroundFound = true;
            scanState.ForegroundCpuComparable = canReuseMemory;
        }
        if (AiKnownGameProcessPolicy.IsKnownGame(name))
            scanState.GameActive = true;
        if (cpuKnown)
            _processCpuHistory.Record(nativeProcess);
        return (snapshotProcess, processId, name, cpu, cpuKnown, previouslySeen, canReuseMemory, previousCpu);
    }

    private void SampleFallbackProcessAppsPhase(
        SampleFallbackScanState scanState, RustNativeCore.AdaptiveProcessCpuSnapshotRow nativeProcess, AdaptiveProcessSnapshotEntry snapshotProcess, int processId, string name, TimeSpan cpu, bool cpuKnown, bool previouslySeen, bool canReuseMemory, TimeSpan previousCpu)
    {
        if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
        {
            scanState.OneDriveInstanceCount++;
            scanState.OneDrivePid = processId;
            scanState.OneDriveCpuComparable = canReuseMemory;
            scanState.OneDriveMemoryTarget = scanState.OneDriveInstanceCount == 1 ? snapshotProcess : null;
            scanState.OneDriveMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
        {
            scanState.DropboxInstanceCount++;
            scanState.DropboxPid = processId;
            scanState.DropboxCpuComparable = canReuseMemory;
            scanState.DropboxMemoryTarget = scanState.DropboxInstanceCount == 1 ? snapshotProcess : null;
            scanState.DropboxMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
        {
            scanState.EpicInstanceCount++;
            scanState.EpicPid = processId;
            scanState.EpicCpuComparable = canReuseMemory;
            scanState.EpicMemoryTarget = scanState.EpicInstanceCount == 1 ? snapshotProcess : null;
            scanState.EpicMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
        {
            scanState.QbtInstanceCount++;
            scanState.QbtPid = processId;
            scanState.QbtCpuComparable = canReuseMemory;
            scanState.QbtMemoryTarget = scanState.QbtInstanceCount == 1 ? snapshotProcess : null;
            scanState.QbtMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchIndexerInstanceCount++;
            scanState.SearchIndexerPid = processId;
            scanState.SearchIndexerCpuComparable = canReuseMemory;
            scanState.SearchIndexerMemoryTarget = scanState.SearchIndexerInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchIndexerMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchProtocolInstanceCount++;
            scanState.SearchProtocolPid = processId;
            scanState.SearchProtocolCpuComparable = canReuseMemory;
            scanState.SearchProtocolMemoryTarget = scanState.SearchProtocolInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchProtocolMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchFilterInstanceCount++;
            scanState.SearchFilterPid = processId;
            scanState.SearchFilterCpuComparable = canReuseMemory;
            scanState.SearchFilterMemoryTarget = scanState.SearchFilterInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchFilterMemoryReusable = canReuseMemory;
        }

        if (canReuseMemory)
        {
            double delta = (cpu - previousCpu).TotalSeconds;
            if (delta > 0)
            {
                scanState.TotalCpuSeconds += delta;
                if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
                    scanState.OneDriveCpuSeconds += delta;
                else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
                    scanState.DropboxCpuSeconds += delta;
                else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
                    scanState.EpicCpuSeconds += delta;
                else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
                    scanState.QbtCpuSeconds += delta;
                else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchIndexerCpuSeconds += delta;
                else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchProtocolCpuSeconds += delta;
                else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchFilterCpuSeconds += delta;
                if (delta > scanState.TopCpuSeconds)
                {
                    scanState.TopCpuSeconds = delta;
                    scanState.TopProcess = name;
                }
            }
        }
    }
}

