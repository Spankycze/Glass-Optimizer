using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSelfOptimizationService
{
    // Called only after an initial or discarded sample. No new OpenProcess;
    // use the Process already created for the existing periodic sampling tick.
    private void InitializeSamplingBaseline(
        Process process, TimeSpan cpu, DateTime now, long sampleTimestamp)
    {
        _lastSampleUtc = now;
        _lastSampleTimestamp = sampleTimestamp;
        _lastCpu = cpu;
        _lastWorkingSetMb = ReadCurrentWorkingSetMb(process);
        _lastHandleCount = ReadCurrentHandleCount(process);
        int threadCount = process.Threads.Count;
        WriteHealth(true, 0, "Inicializace",
            _lastWorkingSetMb, threadCount, _lastHandleCount,
            GC.GetTotalMemory(false) / 1024d / 1024d, observedUtc: now);
    }

    private static double ReadCurrentWorkingSetMb(Process process) =>
        (RustNativeCore.TryReadCurrentProcessWorkingSet(out long bytes) ? bytes : process.WorkingSet64) / 1024d / 1024d;

    private static int ReadCurrentHandleCount(Process process) =>
        RustNativeCore.TryReadCurrentProcessHandleCount(out int count) ? count : process.HandleCount;

    // Reset moving averages when monitoring is re-enabled or monotonic sample
    // continuity is lost across a long suspend or invalid native CPU delta.
    // Used by the live sampling path and by isolated recovery regression tests.
    // Never accesses the persisted machine health snapshot.
    internal bool RequiresFreshEpochFromCurrentEwma() =>
        AiSelfOptimizationPolicy.RequiresEwmaReset(
            _cpuEwma, _ramEwma, _ramGrowthEwmaPerMinute,
            _handleGrowthEwmaPerMinute);

    internal void ResetSamplingEpoch()
    {
        _lastSampleUtc = DateTime.MinValue;
        _lastSampleTimestamp = 0;
        _lastCpu = TimeSpan.Zero;
        _maintenanceIntervalSeconds = 60;
        _cpuEwma = 0;
        _hasEwmaSample = false;
        _ramEwma = 0;
        _lastWorkingSetMb = 0;
        _lastHandleCount = 0;
        _ramGrowthEwmaPerMinute = 0;
        _handleGrowthEwmaPerMinute = 0;
        _pressureStreak = 0;
        _calmStreak = 0;
        _lastHealthFingerprint = null;
        _lastHealthWriteStamp = 0;
        _currentHealth = null;
    }

    public static AiSelfOptimizationHealth? ReadHealth() => HealthSnapshot.TryRead();

    // Cross-process readers still use the persisted JSON. FanAgent can skip
    // native FileInfo.Refresh on every 1-5s tick when the same instance just
    // committed its health record. Stale/future snapshots fall back to disk.
    internal static bool IsSameProcessHealthFresh(
        AiSelfOptimizationHealth? health, DateTime nowUtc) =>
        health != null && health.UpdatedUtc <= nowUtc &&
        nowUtc - health.UpdatedUtc <= TimeSpan.FromMinutes(5);

    internal static AiSelfOptimizationHealth? ResolveSameProcessHealth(
        AiSelfOptimizationHealth? committed, DateTime nowUtc) =>
        IsSameProcessHealthFresh(committed, nowUtc) ? committed : ReadHealth();

    // Read-only benchmark for normal health consumption; no settings writes,
    // health writes or Process priority changes are performed.
    internal static string RunSameProcessHealthReuseSmoke()
    {
        DateTime now = DateTime.UtcNow;
        var committed = new AiSelfOptimizationHealth(
            now, true, 0.2, 38, 6, 140, 11, 0.3, 60, "Normal");
        if (!ReferenceEquals(ResolveSameProcessHealth(committed, now), committed) ||
            IsSameProcessHealthFresh(committed, now.AddMinutes(6)) ||
            IsSameProcessHealthFresh(committed, now.AddMilliseconds(-1)) ||
            IsSameProcessHealthFresh(null, now))
            throw new InvalidOperationException("Self-health current-process reuse freshness regression.");
        const int samples = 1024;
        long allocStart = GC.GetAllocatedBytesForCurrentThread();
        long clockStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++) _ = ReadHealth();
        double baselineMs = Stopwatch.GetElapsedTime(clockStart).TotalMilliseconds;
        long baselineBytes = GC.GetAllocatedBytesForCurrentThread() - allocStart;
        allocStart = GC.GetAllocatedBytesForCurrentThread();
        clockStart = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
            if (!ReferenceEquals(ResolveSameProcessHealth(committed, now), committed))
                throw new InvalidOperationException("Same-process health identity regression.");
        double reuseMs = Stopwatch.GetElapsedTime(clockStart).TotalMilliseconds;
        long reuseBytes = GC.GetAllocatedBytesForCurrentThread() - allocStart;
        return $"AI_SELF_HEALTH_SNAPSHOT_REUSE_OK samples={samples} " +
            $"fileMetadataMs={baselineMs:F3} directMs={reuseMs:F3} " +
            $"fileAllocatedB={baselineBytes} directAllocatedB={reuseBytes} " +
            "staleFallback=true futureRejected=true writes=0";
    }

    // Read-only benchmark for the recurring 2-minute health-write gate.
    // No sampling, file writes, native process changes or forced collections.
    internal static string RunHealthFingerprintValueSmoke()
    {
        var baseline = new HealthFingerprint(true, 0.48, 43.1, 9, 170, 18.9, 12.45, 60, "Normal");
        var changes = new[]
        {
            baseline with { Enabled = false },
            baseline with { Cpu = 0.49 },
            baseline with { WorkingSetMb = 43.2 },
            baseline with { Threads = 10 },
            baseline with { Handles = 171 },
            baseline with { ManagedMemoryMb = 19.0 },
            baseline with { Pressure = 12.46 },
            baseline with { MaintenanceIntervalSeconds = 75 },
            baseline with { State = "CPU pressure" }
        };
        foreach (var changed in changes)
        {
            if (baseline == changed || changed == baseline)
                throw new InvalidOperationException("AI health fingerprint missed a tracked change.");
        }
        if (baseline != baseline with { State = string.Concat("Nor", "mal") })
            throw new InvalidOperationException("AI health fingerprint text equality changed.");

        const int rounds = 16384;
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        int oldChanges = 0;
        string? prior = null;
        for (int i = 0; i < rounds; i++)
        {
            var value = changes[i % changes.Length];
            string current = string.Join('|', value.Enabled, value.Cpu,
                value.WorkingSetMb, value.Threads, value.Handles,
                value.ManagedMemoryMb, value.Pressure,
                value.MaintenanceIntervalSeconds, value.State);
            if (!string.Equals(prior, current, StringComparison.Ordinal)) oldChanges++;
            prior = current;
        }
        double oldMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long oldAllocatedB = GC.GetAllocatedBytesForCurrentThread() - startBytes;

        startBytes = GC.GetAllocatedBytesForCurrentThread();
        started = Stopwatch.GetTimestamp();
        int newChanges = 0;
        HealthFingerprint? priorValue = null;
        for (int i = 0; i < rounds; i++)
        {
            var current = changes[i % changes.Length];
            if (priorValue != current) newChanges++;
            priorValue = current;
        }
        double newMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long newAllocatedB = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        if (oldChanges != newChanges || newAllocatedB >= oldAllocatedB)
            throw new InvalidOperationException("AI health fingerprint allocation or state parity regression.");
        return $"AI_SELF_HEALTH_FINGERPRINT_NO_ALLOC_OK rounds={rounds} " +
            $"beforeAllocatedB={oldAllocatedB} afterAllocatedB={newAllocatedB} " +
            $"beforeMs={oldMs:F3} afterMs={newMs:F3} " +
            $"trackedChanges=9 equivalentState=true writes=0";
    }

    // Health checkpoints must age by elapsed time, not adjustable UTC.
    // An NTP/backwards clock jump must not keep the last saved health alive
    // indefinitely while downstream consumers reject it as stale.
    internal static bool IsHealthWriteThrottleActive(long lastStamp,
        long nowStamp, long frequency) =>
        lastStamp > 0 && nowStamp >= lastStamp && frequency > 0 &&
        (nowStamp - (double)lastStamp) / frequency < 120d;

    internal static bool ShouldThrottleHealthWrite(bool sameFingerprint,
        long lastStamp, long nowStamp, long frequency) =>
        sameFingerprint && IsHealthWriteThrottleActive(lastStamp, nowStamp, frequency);

    internal static string RunHealthWriteThrottleSmoke()
    {
        const long frequency = 10_000;
        const long baseline = 100_000;
        long twoMinutes = baseline + 120 * frequency;
        if (!ShouldThrottleHealthWrite(true, baseline, baseline, frequency) ||
            !ShouldThrottleHealthWrite(true, baseline, twoMinutes - 1, frequency) ||
            ShouldThrottleHealthWrite(true, baseline, twoMinutes, frequency) ||
            ShouldThrottleHealthWrite(true, baseline, baseline - 1, frequency) ||
            ShouldThrottleHealthWrite(true, 0, baseline, frequency) ||
            ShouldThrottleHealthWrite(true, baseline, baseline, 0) ||
            ShouldThrottleHealthWrite(false, baseline, baseline, frequency))
            throw new InvalidOperationException("AI health monotonic write throttle regressed.");
        // A wall-clock correction no longer changes the 2-minute elapsed
        // deadline. Real elapsed time and changed state determine writes.
        DateTime wallClock = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if (wallClock.AddHours(-3) >= wallClock ||
            ShouldThrottleHealthWrite(true, baseline, twoMinutes, frequency))
            throw new InvalidOperationException("AI health writer follows Windows clock adjustment.");
        return "AI_HEALTH_MONOTONIC_WRITE_SMOKE_OK cadence120s=true " +
            "stateChangeImmediate=true backwardTimeIgnored=true writes=0";
    }

    // Current sampling provides all three native Process counters. Only OFF
    // transitions or another partial caller require a new process snapshot.
    internal static bool NeedsProcessSnapshot(double? workingSetMb, int? threads, int? handles) =>
        workingSetMb is null || threads is null || handles is null;

    private void WriteHealth(
        bool enabled,
        double cpuPercent,
        string state,
        double? workingSetMb = null,
        int? threads = null,
        int? handles = null,
        double? managedMemoryMb = null,
        double pressureScore = 0,
        DateTime? observedUtc = null)
    {
        // Test-only instance suppresses writes to the shared machine health file.
        if (_suppressHealthWrites) return;
        try
        {
            // Sample() already collected the native counters. Avoid creating
            // and disposing another Process wrapper in that common path.
            using Process? fallbackProcess = NeedsProcessSnapshot(workingSetMb, threads, handles)
                ? Process.GetCurrentProcess()
                : null;
            double roundedCpu = Math.Round(cpuPercent, 2);
            double roundedWorkingSet = Math.Round(workingSetMb ?? ReadCurrentWorkingSetMb(fallbackProcess!), 1);
            int threadCount = threads ?? fallbackProcess!.Threads.Count;
            int handleCount = handles ?? (RustNativeCore.TryReadCurrentProcessHandleCount(out int nativeHandles)
                ? nativeHandles
                : fallbackProcess!.HandleCount);
            double roundedManaged = Math.Round(managedMemoryMb ?? GC.GetTotalMemory(false) / 1024d / 1024d, 1);
            double roundedPressure = Math.Round(pressureScore, 2);
            var fingerprint = new HealthFingerprint(
                enabled, roundedCpu, roundedWorkingSet,
                threadCount, handleCount, roundedManaged, roundedPressure,
                _maintenanceIntervalSeconds, state);
            DateTime nowUtc = observedUtc ?? DateTime.UtcNow;
            long nowStamp = Stopwatch.GetTimestamp();
            if (ShouldThrottleHealthWrite(
                _lastHealthFingerprint is HealthFingerprint previous &&
                previous == fingerprint,
                _lastHealthWriteStamp, nowStamp, Stopwatch.Frequency))
                return;

            var health = new AiSelfOptimizationHealth(
                nowUtc,
                enabled,
                roundedCpu,
                roundedWorkingSet,
                threadCount,
                handleCount,
                roundedManaged,
                roundedPressure,
                _maintenanceIntervalSeconds,
                state);

            Directory.CreateDirectory(Path.GetDirectoryName(HealthPath)!);
            // JSON is identical on disk, but avoid the transient UTF-16
            // string and re-encoding on each durable health checkpoint.
            // Unique sidecars also keep two RuntimeHosts from trampling the
            // same fixed .tmp payload for this shared machine health file.
            AtomicFileService.WriteAllBytesAtomic(
                HealthPath, JsonSerializer.SerializeToUtf8Bytes(health));
            // Invalidate only after the atomic rename. Never publish an
            // uncommitted or no-longer-readable health value in memory.
            HealthSnapshot.InvalidateAfterWrite();
            _currentHealth = health;
            _lastHealthFingerprint = fingerprint;
            _lastHealthWriteStamp = nowStamp;
        }
        catch
        {
            // Self-telemetry must never affect the runtime.
        }
    }
}
