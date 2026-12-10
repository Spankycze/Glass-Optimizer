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

    private void ReportProcessSampleMetricPhase(DateTime now, long cpuBeforeTicks, bool comparableCpuWindow, int comparableCpuCounters, int processCount, bool foregroundCpuComparable, int invalidCpuCounterDeltas, double elapsed, double totalPercent, bool foregroundFound, double thisSampleMs, long thisSampleAllocatedB)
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

