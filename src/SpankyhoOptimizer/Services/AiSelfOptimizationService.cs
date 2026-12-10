using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed record AiSelfOptimizationHealth(
    DateTime UpdatedUtc,
    bool Enabled,
    double ProcessCpuPercent,
    double WorkingSetMb,
    int Threads,
    int Handles,
    double ManagedMemoryMb,
    double PressureScore,
    int MaintenanceIntervalSeconds,
    string State);

public sealed partial class AiSelfOptimizationService
{
    // Processor topology is stable throughout the lifetime of the agent.
    // Avoid reevaluating Environment.ProcessorCount on each native sample.
    private static readonly int ProcessCpuNormalizationCores = Math.Max(1, Environment.ProcessorCount);
    private readonly bool _suppressHealthWrites;
    public AiSelfOptimizationService() { }
    internal AiSelfOptimizationService(bool suppressHealthWrites) =>
        _suppressHealthWrites = suppressHealthWrites;

    private static readonly string HealthPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer",
        "ai-self-optimization-health.json");
    private static readonly ObservedJsonSnapshotCache<AiSelfOptimizationHealth> HealthSnapshot = new(HealthPath);

    private DateTime _lastSampleUtc = DateTime.MinValue;
    private long _lastSampleTimestamp;
    private TimeSpan _lastCpu = TimeSpan.Zero;
    private int _maintenanceIntervalSeconds = 60;
    private double _cpuEwma;
    private bool _hasEwmaSample;
    private double _ramEwma;
    private double _lastWorkingSetMb;
    private int _lastHandleCount;
    private double _ramGrowthEwmaPerMinute;
    private double _handleGrowthEwmaPerMinute;
    private int _pressureStreak;
    private int _calmStreak;
    private bool? _lastEnabledState;
    private readonly record struct HealthFingerprint(
        bool Enabled, double Cpu, double WorkingSetMb, int Threads,
        int Handles, double ManagedMemoryMb, double Pressure,
        int MaintenanceIntervalSeconds, string State);

    // Value-type equality avoids boxing all eight numbers and allocating
    // a formatted string at every pressure sample before the 2-minute
    // persisted-health write throttle has even been evaluated.
    private HealthFingerprint? _lastHealthFingerprint;
    private long _lastHealthWriteStamp; // monotonic persistence throttle
    // Published by this FanAgent process only after an atomic health write.
    // Reuse this immutable record for same-loop consumers instead of stat-ing
    // and parsing the same JSON via the read-only cross-process bridge.
    private AiSelfOptimizationHealth? _currentHealth;
    internal AiSelfOptimizationHealth? CurrentHealth => _currentHealth;

    public int Sample(bool enabled) => Sample(enabled, AiWorkloadClass.Unknown);

    public int Sample(bool enabled, AiWorkloadClass workload)
    {
        if (!enabled)
        {
            if (_lastEnabledState != false)
            {
                ResetSamplingEpoch();
                WriteHealth(false, 0, "OFF");
            }
            _lastEnabledState = false;
            return _maintenanceIntervalSeconds;
        }

        // Disabled monitoring performs no high-resolution clock query.
        long sampleTimestamp = Stopwatch.GetTimestamp();
        // Compute the monotonic elapsed interval once, reusing it for both
        // epoch validation and the cached sampling interval admission.
        double sinceLastSampleMs = 0;
        bool validEpoch = _lastEnabledState == true &&
            AiSelfOptimizationPolicy.TryMonotonicElapsedMilliseconds(
                _lastSampleTimestamp, sampleTimestamp, Stopwatch.Frequency,
                out sinceLastSampleMs);
        if (!validEpoch)
            ResetSamplingEpoch();
        _lastEnabledState = true;
        // Cached ticks reuse the integer cadence policy, avoiding a TimeSpan
        // conversion while retaining the native sample schedule.
        int sampleIntervalMs = AiSelfOptimizationPolicy.SamplingIntervalMilliseconds(workload);
        // Clock corrections must not force a process snapshot or delay it.
        if (validEpoch && sinceLastSampleMs < sampleIntervalMs)
            return _maintenanceIntervalSeconds;

        // The common cached tick needs no wall-clock read; only a real
        // native sample uses UTC for the persisted human-readable timestamp.
        DateTime now = DateTime.UtcNow;
        using Process process = Process.GetCurrentProcess();
        if (!RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan cpu))
        {
            ResetSamplingEpoch();
            return _maintenanceIntervalSeconds;
        }

        if (_lastSampleTimestamp == 0)
        {
            InitializeSamplingBaseline(process, cpu, now, sampleTimestamp);
            return _maintenanceIntervalSeconds;
        }

        // Reuse the already validated monotonic interval from the admission
        // check, avoiding a duplicate elapsed-time calculation on native ticks.
        // A missing/invalid epoch was reset and returned at baseline above.
        double elapsedMs = sinceLastSampleMs;
        if (!AiSelfOptimizationPolicy.TryProcessCpuPercent(
                _lastCpu, cpu, elapsedMs, ProcessCpuNormalizationCores,
                out double cpuPercent))
        {
            // Never blend corrupt process counters into EMA/pressure votes.
            // The Process wrapper already exists: reuse it for new baseline.
            ResetSamplingEpoch();
            InitializeSamplingBaseline(process, cpu, now, sampleTimestamp);
            return _maintenanceIntervalSeconds;
        }

        // Sample lightweight process counters before the thread enumeration;
        // all values still belong to the same scheduled native sample.
        double workingSetMb = ReadCurrentWorkingSetMb(process);
        int handles = ReadCurrentHandleCount(process);
        int threads = process.Threads.Count;
        double managedMemoryMb = GC.GetTotalMemory(false) / 1024d / 1024d;

        // Both growth sensors share the same monotonic sampling interval.
        // Compute its reciprocal once rather than dividing both counters.
        double perMinuteScale = 1d / Math.Max(0.05, elapsedMs / 60000d);
        double ramGrowthPerMinute = Math.Clamp(
            Math.Max(0, workingSetMb - _lastWorkingSetMb) * perMinuteScale,
            0,
            250);
        double handleGrowthPerMinute = Math.Clamp(
            Math.Max(0, handles - _lastHandleCount) * perMinuteScale,
            0,
            3000);

        _lastSampleUtc = now;
        _lastSampleTimestamp = sampleTimestamp;
        _lastCpu = cpu;
        _lastWorkingSetMb = workingSetMb;
        _lastHandleCount = handles;

        _cpuEwma = AiSelfOptimizationPolicy.BlendEwma(
            _cpuEwma, cpuPercent, 0.72, _hasEwmaSample);
        _ramEwma = AiSelfOptimizationPolicy.BlendEwma(
            _ramEwma, workingSetMb, 0.82, _hasEwmaSample);
        _ramGrowthEwmaPerMinute = AiSelfOptimizationPolicy.BlendEwma(
            _ramGrowthEwmaPerMinute, ramGrowthPerMinute, 0.72, _hasEwmaSample);
        _handleGrowthEwmaPerMinute = AiSelfOptimizationPolicy.BlendEwma(
            _handleGrowthEwmaPerMinute, handleGrowthPerMinute, 0.72, _hasEwmaSample);
        // Sensor failures must not poison every future EMA sample.
        // The current interval remains unknown and re-baselines immediately;
        // do not vote it as calm or pressured using corrupt history.
        if (RequiresFreshEpochFromCurrentEwma())
        {
            ResetSamplingEpoch();
            InitializeSamplingBaseline(process, cpu, now, sampleTimestamp);
            return _maintenanceIntervalSeconds;
        }
        _hasEwmaSample = true;

        double pressureScore = AiSelfOptimizationPolicy.ComputePressureScore(
            _cpuEwma,
            _ramEwma,
            threads,
            handles,
            _ramGrowthEwmaPerMinute,
            _handleGrowthEwmaPerMinute);

        bool pressured = AiSelfOptimizationPolicy.IsPressured(
            pressureScore,
            managedMemoryMb,
            _ramGrowthEwmaPerMinute,
            _handleGrowthEwmaPerMinute);
        bool calm = AiSelfOptimizationPolicy.IsCalm(
            pressureScore,
            managedMemoryMb,
            _ramGrowthEwmaPerMinute,
            _handleGrowthEwmaPerMinute);
        _pressureStreak = pressured ? _pressureStreak + 1 : 0;
        _calmStreak = calm ? _calmStreak + 1 : 0;

        if (_pressureStreak >= 2)
        {
            _maintenanceIntervalSeconds = Math.Min(240, _maintenanceIntervalSeconds + 30);
            _pressureStreak = 0;
        }
        else if (_calmStreak >= 3)
        {
            _maintenanceIntervalSeconds = Math.Max(45, _maintenanceIntervalSeconds - 15);
            _calmStreak = 0;
        }

        _maintenanceIntervalSeconds = AiSelfOptimizationPolicy.ApplyWorkloadFloor(
            _maintenanceIntervalSeconds,
            workload);

        string state = AiSelfOptimizationPolicy.State(
            pressureScore,
            _maintenanceIntervalSeconds,
            _ramGrowthEwmaPerMinute,
            _handleGrowthEwmaPerMinute);

        WriteHealth(true, cpuPercent, state, workingSetMb, threads, handles, managedMemoryMb, pressureScore, observedUtc: now);
        return _maintenanceIntervalSeconds;
    }


}
