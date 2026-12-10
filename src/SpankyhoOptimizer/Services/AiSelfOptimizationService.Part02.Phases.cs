using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSelfOptimizationService
{

    private void WriteHealthPhase(bool enabled, double cpuPercent, string state, double? workingSetMb, int? threads, int? handles, double? managedMemoryMb, double pressureScore, DateTime? observedUtc)
    {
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
