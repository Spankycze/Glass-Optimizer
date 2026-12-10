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

    private (int, int, int, double?, double?, double?, double?, double?, double?) ReadWorkingSetSamples(CancellationToken token, bool refreshWorkingSet, int nativeWorkingSetReads, int cachedWorkingSetReads, int oneDriveInstanceCount, int dropboxInstanceCount, int epicInstanceCount, int qbtInstanceCount, int searchIndexerInstanceCount, int searchProtocolInstanceCount, int searchFilterInstanceCount, AdaptiveProcessSnapshotEntry? oneDriveMemoryTarget, AdaptiveProcessSnapshotEntry? dropboxMemoryTarget, AdaptiveProcessSnapshotEntry? epicMemoryTarget, AdaptiveProcessSnapshotEntry? qbtMemoryTarget, AdaptiveProcessSnapshotEntry? searchIndexerMemoryTarget, AdaptiveProcessSnapshotEntry? searchProtocolMemoryTarget, AdaptiveProcessSnapshotEntry? searchFilterMemoryTarget, bool oneDriveMemoryReusable, bool dropboxMemoryReusable, bool epicMemoryReusable, bool qbtMemoryReusable, bool searchIndexerMemoryReusable, bool searchProtocolMemoryReusable, bool searchFilterMemoryReusable, int duplicateWorkingSetCandidates, double? oneDriveWorkingSetMiB, double? dropboxWorkingSetMiB, double? epicWorkingSetMiB, double? qbtWorkingSetMiB, double? searchIndexerWorkingSetMiB, double? searchProtocolWorkingSetMiB, double? searchFilterWorkingSetMiB)
    {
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

        return (nativeWorkingSetReads, cachedWorkingSetReads, duplicateWorkingSetCandidates, oneDriveWorkingSetMiB, dropboxWorkingSetMiB, qbtWorkingSetMiB, searchIndexerWorkingSetMiB, searchProtocolWorkingSetMiB, searchFilterWorkingSetMiB);
    }

    private void ReportProcessSampleMetrics(DateTime now, bool metricDue, long cpuBeforeTicks, long sampleStart, long allocatedAtStart, bool refreshWorkingSet, int nativeWorkingSetReads, int cachedWorkingSetReads, bool foregroundFound, bool foregroundCpuComparable, bool comparableCpuWindow, double elapsed, int reusedProcessNames, int nativeProcessNames, int nativeCpuReadAttempts, int processCount, int comparableCpuCounters, int invalidCpuCounterDeltas, int duplicateWorkingSetCandidates, int processThreadCount, double totalPercent)
    {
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
            ReportProcessSampleMetricPhase(now, cpuBeforeTicks, comparableCpuWindow, comparableCpuCounters, processCount, foregroundCpuComparable, invalidCpuCounterDeltas, elapsed, totalPercent, foregroundFound, thisSampleMs, thisSampleAllocatedB);
    }
    }
}

