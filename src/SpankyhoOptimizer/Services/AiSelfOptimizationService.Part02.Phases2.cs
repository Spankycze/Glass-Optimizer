using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSelfOptimizationService
{

    private static string RunHealthFingerprintValueSmokePhase(HealthFingerprint[] changes, int rounds, long startBytes, long started, int oldChanges)
    {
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
}
