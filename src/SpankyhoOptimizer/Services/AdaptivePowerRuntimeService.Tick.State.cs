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
}

