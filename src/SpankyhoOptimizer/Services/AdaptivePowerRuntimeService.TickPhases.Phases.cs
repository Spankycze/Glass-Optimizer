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
        var scanState = new SampleFallbackScanState
        {
            ForegroundFromSnapshot = foregroundFromSnapshot,
            ForegroundFound = foregroundFound,
            ForegroundCpuComparable = foregroundCpuComparable,
            ReusedProcessNames = reusedProcessNames,
            NativeProcessNames = nativeProcessNames,
            NativeCpuReadAttempts = nativeCpuReadAttempts,
            ProcessCount = processCount,
            ComparableCpuCounters = comparableCpuCounters,
            InvalidCpuCounterDeltas = invalidCpuCounterDeltas,
            TotalCpuSeconds = totalCpuSeconds,
            TopCpuSeconds = topCpuSeconds,
            OneDriveCpuSeconds = oneDriveCpuSeconds,
            DropboxCpuSeconds = dropboxCpuSeconds,
            EpicCpuSeconds = epicCpuSeconds,
            QbtCpuSeconds = qbtCpuSeconds,
            SearchIndexerCpuSeconds = searchIndexerCpuSeconds,
            SearchProtocolCpuSeconds = searchProtocolCpuSeconds,
            SearchFilterCpuSeconds = searchFilterCpuSeconds,
            OneDriveCpuComparable = oneDriveCpuComparable,
            DropboxCpuComparable = dropboxCpuComparable,
            EpicCpuComparable = epicCpuComparable,
            QbtCpuComparable = qbtCpuComparable,
            SearchIndexerCpuComparable = searchIndexerCpuComparable,
            SearchProtocolCpuComparable = searchProtocolCpuComparable,
            SearchFilterCpuComparable = searchFilterCpuComparable,
            OneDriveInstanceCount = oneDriveInstanceCount,
            DropboxInstanceCount = dropboxInstanceCount,
            EpicInstanceCount = epicInstanceCount,
            QbtInstanceCount = qbtInstanceCount,
            QbtPid = qbtPid,
            SearchIndexerInstanceCount = searchIndexerInstanceCount,
            SearchProtocolInstanceCount = searchProtocolInstanceCount,
            SearchFilterInstanceCount = searchFilterInstanceCount,
            OneDrivePid = oneDrivePid,
            DropboxPid = dropboxPid,
            EpicPid = epicPid,
            SearchIndexerPid = searchIndexerPid,
            SearchProtocolPid = searchProtocolPid,
            SearchFilterPid = searchFilterPid,
            OneDriveMemoryTarget = oneDriveMemoryTarget,
            DropboxMemoryTarget = dropboxMemoryTarget,
            EpicMemoryTarget = epicMemoryTarget,
            QbtMemoryTarget = qbtMemoryTarget,
            SearchIndexerMemoryTarget = searchIndexerMemoryTarget,
            SearchProtocolMemoryTarget = searchProtocolMemoryTarget,
            SearchFilterMemoryTarget = searchFilterMemoryTarget,
            OneDriveMemoryReusable = oneDriveMemoryReusable,
            DropboxMemoryReusable = dropboxMemoryReusable,
            EpicMemoryReusable = epicMemoryReusable,
            QbtMemoryReusable = qbtMemoryReusable,
            SearchIndexerMemoryReusable = searchIndexerMemoryReusable,
            SearchProtocolMemoryReusable = searchProtocolMemoryReusable,
            SearchFilterMemoryReusable = searchFilterMemoryReusable,
            ProcessThreadCount = processThreadCount,
            TopProcess = topProcess,
            GameActive = gameActive,
            Processes = processes,
        };
        foreach (var nativeProcess in processes)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var basic = SampleFallbackProcessBasicPhase(scanState, nativeProcess, token, foregroundPid, elapsed, logical);
                SampleFallbackProcessAppsPhase(scanState, nativeProcess, basic.SnapshotProcess, basic.ProcessId, basic.Name, basic.Cpu, basic.CpuKnown, basic.PreviouslySeen, basic.CanReuseMemory, basic.PreviousCpu);
            }
            catch (Exception ex) when (ex is InvalidOperationException or
                System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException)
            {
                // Native snapshot entries can disappear before later reads.
            }
        }
        return (scanState.ForegroundFromSnapshot, scanState.ForegroundFound, scanState.ForegroundCpuComparable, scanState.ReusedProcessNames, scanState.NativeProcessNames, scanState.NativeCpuReadAttempts, scanState.ProcessCount, scanState.ComparableCpuCounters, scanState.InvalidCpuCounterDeltas, scanState.TotalCpuSeconds, scanState.TopCpuSeconds, scanState.OneDriveCpuSeconds, scanState.DropboxCpuSeconds, scanState.QbtCpuSeconds, scanState.SearchIndexerCpuSeconds, scanState.SearchProtocolCpuSeconds, scanState.SearchFilterCpuSeconds, scanState.OneDriveCpuComparable, scanState.DropboxCpuComparable, scanState.QbtCpuComparable, scanState.SearchIndexerCpuComparable, scanState.SearchProtocolCpuComparable, scanState.SearchFilterCpuComparable, scanState.OneDriveInstanceCount, scanState.DropboxInstanceCount, scanState.EpicInstanceCount, scanState.QbtInstanceCount, scanState.QbtPid, scanState.SearchIndexerInstanceCount, scanState.SearchProtocolInstanceCount, scanState.SearchFilterInstanceCount, scanState.OneDrivePid, scanState.DropboxPid, scanState.SearchIndexerPid, scanState.SearchProtocolPid, scanState.SearchFilterPid, scanState.OneDriveMemoryTarget, scanState.DropboxMemoryTarget, scanState.EpicMemoryTarget, scanState.QbtMemoryTarget, scanState.SearchIndexerMemoryTarget, scanState.SearchProtocolMemoryTarget, scanState.SearchFilterMemoryTarget, scanState.OneDriveMemoryReusable, scanState.DropboxMemoryReusable, scanState.EpicMemoryReusable, scanState.QbtMemoryReusable, scanState.SearchIndexerMemoryReusable, scanState.SearchProtocolMemoryReusable, scanState.SearchFilterMemoryReusable, scanState.ProcessThreadCount, scanState.TopProcess, scanState.GameActive, null);
    }
}

