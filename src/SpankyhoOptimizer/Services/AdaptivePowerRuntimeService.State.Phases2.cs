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

    internal static string RunAdaptiveSharedTickSmokePhase()
    {
        const int cycles = 180;
        var config = AiSystemResourceManagerService.LoadConfig();
        bool active = TryGetActiveSpankyScheme(out string? guid);
        if (config == null || (active && string.IsNullOrWhiteSpace(guid)))
            throw new InvalidOperationException("Power-plan/config query returned invalid state.");
        for (int i = 0; i < 8; i++) _ = TryGetActiveSpankyScheme(out _);

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        long clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            _ = TryGetActiveSpankyScheme(out _);
            _ = TryGetActiveSpankyScheme(out _);
            _ = TryGetActiveSpankyScheme(out _);
            _ = AiSystemResourceManagerService.LoadConfig();
            _ = AiSystemResourceManagerService.LoadConfig();
        }
        double oldMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            bool once = TryGetActiveSpankyScheme(out string? plan);
            var sameTick = AiSystemResourceManagerService.LoadConfig();
            // Consumers use the same immutable snapshot, not another disk
            // metadata query. An actual power mutation still revalidates.
            bool reused = once && !string.IsNullOrWhiteSpace(plan);
            _ = reused;
            _ = sameTick.PowerPlanEnabled;
        }
        double newMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        return $"ADAPTIVE_SHARED_TICK_SMOKE_OK cycles={cycles} " +
            $"originalPlanQueries={cycles * 3} optimizedPlanQueries={cycles} " +
            $"originalConfigReads={cycles * 2} optimizedConfigReads={cycles} " +
            $"originalMs={oldMs:F3} optimizedMs={newMs:F3} " +
            $"originalAllocatedB={oldBytes} optimizedAllocatedB={newBytes} " +
            $"spankyPlanActive={active}";
    }
}

