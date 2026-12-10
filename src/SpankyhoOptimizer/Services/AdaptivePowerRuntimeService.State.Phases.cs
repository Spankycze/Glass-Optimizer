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

    internal static string RunAdaptiveStatusHotpathSmokePhase()
    {
        // Test current/legacy source selection without any disk writes.
        _ = AdaptivePowerRuntimePathPolicy.RunFunctionalSmoke();
        // A jittering blocker alone must not trigger 120 atomic file writes.
        // A mode or game-state change must still publish immediately.
        DateTime start = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var steady = new AdaptivePowerStatusKey("Balanced", false, false, 20, 4, "Stable");
        AdaptivePowerStatusKey? current = null;
        DateTime last = DateTime.MinValue;
        int writes = 0;
        for (int i = 0; i < 120; i++)
        {
            DateTime now = start.AddSeconds(i);
            if (!ShouldWriteAdaptiveStatus(current, steady, last, now)) continue;
            current = steady;
            last = now;
            writes++;
        }
        if (writes != 24 ||
            ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(4)) ||
            !ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(5)) ||
            !ShouldWriteAdaptiveStatus(steady,
                new AdaptivePowerStatusKey("Performance", true, false, 12, 4, "Stable"),
                start, start.AddSeconds(1)) ||
            !ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(-1)))
            throw new InvalidOperationException("Adaptive status I/O pacing or critical-transition regression.");
        // Read-only same-host comparison. No settings/file mutations.
        const int samples = 240;
        var status = ReadStatus();
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        long clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++) _ = ReadStatus();
        double diskMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long diskBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
            _ = IsStatusFresh(status, DateTime.UtcNow);
        double memoryMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long memoryBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        return $"ADAPTIVE_STATUS_IO_SMOKE_OK jitterWritesOld=120 jitterWritesNew={writes} " +
            $"criticalImmediate=true samples={samples} fileReadMs={diskMs:F3} " +
            $"sameAgentMs={memoryMs:F3} fileReadAllocB={diskBytes} sameAgentAllocB={memoryBytes} " +
            $"statusPresent={status != null}";
    }
}

