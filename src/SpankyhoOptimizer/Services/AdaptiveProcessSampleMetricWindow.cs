using System;
using System.Diagnostics;

namespace SpankyhoOptimizer.Services;

internal sealed class AdaptiveProcessSampleMetricWindow : IDisposable
{
    internal readonly record struct Snapshot(
        int Scans, double MeanMs, double MinMs, double MaxMs,
        double MeanAllocatedB, long MaxAllocatedB,
        double MeanProcesses, int MaxProcesses, double MeanThreads, int MaxThreads,
        long NativeNameReads, long ReusedNames,
        long NativeWorkingSetReads, long WorkingSetCacheHits,
        int WorkingSetRefreshes, long DuplicateCandidatesSkipped,
        long NativeCpuReadAttempts, long CpuAccessDenied,
        long SuppressedDeniedCpuReads);

    private int _scans;
    private double _sumMs, _minMs, _maxMs;
    private long _sumAllocated, _maxAllocated, _sumProcesses, _sumThreads;
    private int _maxProcesses, _maxThreads;
    private long _nameReads, _reusedNames, _nativeWorkingSetReads, _cacheHits;
    private int _refreshes;
    private long _duplicatesSkipped;
    private long _cpuNativeReads, _cpuAccessDenied, _cpuDeniedSkipped;
    private RustNativeCore.AdaptiveProcessSampleMetricWindowHandle? _native;

    internal AdaptiveProcessSampleMetricWindow() : this(true) { }

    internal AdaptiveProcessSampleMetricWindow(bool useNative)
    {
        if (useNative)
            _native = RustNativeCore.CreateAdaptiveProcessSampleMetricWindow();
    }

    internal bool IsNative => _native is not null;
    internal int Count => Read().Scans;

    internal void Add(double wallMs, long allocatedB, int processCount, int threadCount,
        int nativeNameReads, int reusedNames,
        int nativeWorkingSetReads, int cacheHits, bool refreshed,
        int duplicateCandidatesSkipped = 0,
        int nativeCpuReadAttempts = 0, int cpuAccessDenied = 0,
        int suppressedDeniedCpuReads = 0)
    {
        if (_native is not null)
        {
            RustNativeCore.AdaptiveProcessSampleMetricAddResult result =
                RustNativeCore.AddAdaptiveProcessSampleMetric(
                    _native, wallMs, allocatedB, processCount, threadCount,
                    nativeNameReads, reusedNames,
                    nativeWorkingSetReads, cacheHits, refreshed,
                    duplicateCandidatesSkipped,
                    nativeCpuReadAttempts, cpuAccessDenied,
                    suppressedDeniedCpuReads);
            if (result is RustNativeCore.AdaptiveProcessSampleMetricAddResult.Added or
                RustNativeCore.AdaptiveProcessSampleMetricAddResult.Rejected)
                return;
            UseManagedFallback();
        }

        ManagedAdd(wallMs, allocatedB, processCount, threadCount,
            nativeNameReads, reusedNames,
            nativeWorkingSetReads, cacheHits, refreshed,
            duplicateCandidatesSkipped,
            nativeCpuReadAttempts, cpuAccessDenied,
            suppressedDeniedCpuReads);
    }

    internal Snapshot Read()
    {
        if (_native is not null &&
            RustNativeCore.TryReadAdaptiveProcessSampleMetric(_native, out Snapshot snapshot))
            return snapshot;
        UseManagedFallback();
        return ReadManaged();
    }

    internal Snapshot TakeAndReset()
    {
        if (_native is not null &&
            RustNativeCore.TryTakeAndResetAdaptiveProcessSampleMetric(_native, out Snapshot snapshot))
            return snapshot;
        UseManagedFallback();
        Snapshot value = ReadManaged();
        ResetManaged();
        return value;
    }

    public void Dispose()
    {
        _native?.Dispose();
        _native = null;
        ResetManaged();
    }

    private void ManagedAdd(double wallMs, long allocatedB, int processCount, int threadCount,
        int nativeNameReads, int reusedNames,
        int nativeWorkingSetReads, int cacheHits, bool refreshed,
        int duplicateCandidatesSkipped,
        int nativeCpuReadAttempts, int cpuAccessDenied,
        int suppressedDeniedCpuReads)
    {
        if (!double.IsFinite(wallMs) || wallMs < 0 ||
            allocatedB < 0 || processCount < 0 || threadCount < 0 ||
            nativeNameReads < 0 || reusedNames < 0 ||
            nativeWorkingSetReads < 0 || cacheHits < 0 ||
            duplicateCandidatesSkipped < 0 ||
            nativeCpuReadAttempts < 0 || cpuAccessDenied < 0 ||
            suppressedDeniedCpuReads < 0)
            return;

        _minMs = _scans == 0 ? wallMs : Math.Min(_minMs, wallMs);
        _maxMs = Math.Max(_maxMs, wallMs);
        _scans++;
        _sumMs += wallMs;
        _sumAllocated += allocatedB;
        _maxAllocated = Math.Max(_maxAllocated, allocatedB);
        _sumProcesses += processCount;
        _maxProcesses = Math.Max(_maxProcesses, processCount);
        _sumThreads += threadCount;
        _maxThreads = Math.Max(_maxThreads, threadCount);
        _nameReads += nativeNameReads;
        _reusedNames += reusedNames;
        _nativeWorkingSetReads += nativeWorkingSetReads;
        _cacheHits += cacheHits;
        if (refreshed) _refreshes++;
        _duplicatesSkipped += duplicateCandidatesSkipped;
        _cpuNativeReads += nativeCpuReadAttempts;
        _cpuAccessDenied += cpuAccessDenied;
        _cpuDeniedSkipped += suppressedDeniedCpuReads;
    }

    private Snapshot ReadManaged() =>
        _scans == 0 ? default : new(
            _scans, _sumMs / _scans, _minMs, _maxMs,
            (double)_sumAllocated / _scans, _maxAllocated,
            (double)_sumProcesses / _scans, _maxProcesses,
            (double)_sumThreads / _scans, _maxThreads,
            _nameReads, _reusedNames, _nativeWorkingSetReads,
            _cacheHits, _refreshes, _duplicatesSkipped,
            _cpuNativeReads, _cpuAccessDenied, _cpuDeniedSkipped);

    private void ResetManaged()
    {
        _scans = 0;
        _sumMs = _minMs = _maxMs = 0;
        _sumAllocated = _maxAllocated = _sumProcesses = _sumThreads = 0;
        _maxProcesses = _maxThreads = 0;
        _nameReads = _reusedNames = _nativeWorkingSetReads = _cacheHits = 0;
        _refreshes = 0;
        _duplicatesSkipped = 0;
        _cpuNativeReads = _cpuAccessDenied = _cpuDeniedSkipped = 0;
    }

    private void UseManagedFallback()
    {
        if (_native is null)
            return;
        _native.Dispose();
        _native = null;
        ResetManaged();
    }

    internal static string RunFunctionalSmoke() =>
        RunFunctionalSmoke(false) + " " + RunFunctionalSmoke(true);

    private static string RunFunctionalSmoke(bool useNative)
    {
        using var stats = new AdaptiveProcessSampleMetricWindow(useNative);
        if (stats.Read().Scans != 0)
            throw new InvalidOperationException("Nonempty telemetry window at startup.");
        stats.Add(10, 100, 100, 200, 20, 80, 5, 0, true, 2, 90, 20, 8);
        stats.Add(20, 150, 120, 240, 10, 110, 0, 5, false);
        stats.Add(30, 50, 90, 180, 15, 75, 5, 0, true);
        var result = stats.TakeAndReset();
        if (result.Scans != 3 || result.MeanMs != 20 ||
            result.MinMs != 10 || result.MaxMs != 30 ||
            result.MeanAllocatedB != 100 || result.MaxAllocatedB != 150 ||
            Math.Abs(result.MeanProcesses - 103.3333333) > 0.001 ||
            result.MaxProcesses != 120 || result.MeanThreads != 206.66666666666666 ||
            result.MaxThreads != 240 || result.NativeNameReads != 45 ||
            result.ReusedNames != 265 || result.NativeWorkingSetReads != 10 ||
            result.WorkingSetCacheHits != 5 || result.WorkingSetRefreshes != 2 ||
            result.DuplicateCandidatesSkipped != 2 ||
            result.NativeCpuReadAttempts != 90 ||
            result.CpuAccessDenied != 20 ||
            result.SuppressedDeniedCpuReads != 8 ||
            stats.Count != 0)
            throw new InvalidOperationException(
                "Adaptive process-sampling minute aggregates were inaccurate.");
        stats.Add(double.NaN, 1, 1, 1, 1, 1, 1, 1, false);
        stats.Add(1, -1, 1, 1, 1, 1, 1, 1, false);
        if (stats.Count != 0)
            throw new InvalidOperationException("Invalid sampling metric accepted.");
        const int rounds = 32768;
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
            stats.Add(2.5, 50, 180, 360, 45, 135, 1, 4, (i & 3) == 0,
                0, 140, 35, 90);
        var hot = stats.TakeAndReset();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (hot.Scans != rounds || hot.WorkingSetRefreshes != rounds / 4 ||
            hot.NativeWorkingSetReads != rounds || hot.WorkingSetCacheHits != rounds * 4 ||
            hot.MaxMs != 2.5 || hot.MeanMs != 2.5 ||
            hot.MeanThreads != 360 || hot.MaxThreads != 360 ||
            hot.DuplicateCandidatesSkipped != 0 ||
            hot.NativeCpuReadAttempts != rounds * 140 ||
            hot.CpuAccessDenied != rounds * 35 ||
            hot.SuppressedDeniedCpuReads != rounds * 90 ||
            bytes > 128)
            throw new InvalidOperationException(
                "Adaptive process sampling telemetry allocated or double-counted.");
        return $"ADAPTIVE_PROCESS_METRIC_WINDOW_SMOKE_OK mode={(useNative ? "native" : "managed")} " +
            $"activeNative={stats.IsNative} scans={rounds} elapsedMs={elapsedMs:0.###} " +
            $"allocBytes={bytes} perMinuteAggregates=true cpuDeniedAttempts=true " +
            "cpuDeniedSkipped=true correctMinMeanMax=true writes=0";
    }
}
