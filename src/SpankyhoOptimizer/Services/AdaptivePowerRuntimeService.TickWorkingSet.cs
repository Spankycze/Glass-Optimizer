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
    }
}

