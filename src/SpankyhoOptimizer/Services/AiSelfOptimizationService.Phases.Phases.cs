using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSelfOptimizationService
{

    private (bool Handled, int Result, TimeSpan Cpu) SampleMeasureCpuPhase(Process process, DateTime now, long sampleTimestamp)
    {
        if (!RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan cpu))
        {
            ResetSamplingEpoch();
            return (true, _maintenanceIntervalSeconds, cpu);
        }

        if (_lastSampleTimestamp == 0)
        {
            InitializeSamplingBaseline(process, cpu, now, sampleTimestamp);
            return (true, _maintenanceIntervalSeconds, cpu);
        }
        return (false, 0, cpu);
    }

    private (bool Handled, int Result, double ElapsedMs, double CpuPercent) SampleMeasurePercentPhase(Process process, TimeSpan cpu, DateTime now, long sampleTimestamp, double sinceLastSampleMs)
    {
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
            return (true, _maintenanceIntervalSeconds, elapsedMs, 0);
        }
        return (false, 0, elapsedMs, cpuPercent);
    }

    private int SampleMeasureCountersPhase(AiWorkloadClass workload, Process process, TimeSpan cpu, DateTime now, long sampleTimestamp, double elapsedMs, double cpuPercent)
    {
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

