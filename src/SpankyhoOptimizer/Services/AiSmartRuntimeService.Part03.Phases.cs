using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{

    internal static string RunWorkloadDictionaryReuseSmokePhase()
    {
        const int rounds = 8192;
        static Dictionary<string, AiSmartWorkloadBaseline> Seed()
        {
            var now = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
            var result = new Dictionary<string, AiSmartWorkloadBaseline>(
                StringComparer.OrdinalIgnoreCase);
            foreach (string key in new[] { "Game", "Interactive", "Background", "Idle" })
                result[key] = new AiSmartWorkloadBaseline(
                    30, 60, 57, 25, 1700, 3600, now);
            return result;
        }

        var beforeMap = Seed();
        var afterMap = Seed();
        var identity = afterMap;
        var startUtc = new DateTime(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        // Warm the same numeric/JIT code without changing either measured map.
        var warm = Seed();
        for (int i = 0; i < 100; i++)
            warm["Game"] = LearnWorkloadBaseline(
                warm["Game"], 65, 72, 48, 1850, 3900, startUtc.AddSeconds(i));

        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
        {
            var next = new Dictionary<string, AiSmartWorkloadBaseline>(
                beforeMap, StringComparer.OrdinalIgnoreCase);
            next["Game"] = LearnWorkloadBaseline(
                next["Game"], 65, 72, 48, 1850, 3900, startUtc.AddSeconds(i));
            beforeMap = next;
        }
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;

        startBytes = GC.GetAllocatedBytesForCurrentThread();
        startTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++)
        {
            afterMap["Game"] = LearnWorkloadBaseline(
                afterMap["Game"], 65, 72, 48, 1850, 3900, startUtc.AddSeconds(i));
        }
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;

        if (!ReferenceEquals(identity, afterMap) ||
            beforeMap.Count != afterMap.Count ||
            !beforeMap["Game"].Equals(afterMap["Game"]) ||
            JsonSerializer.Serialize(beforeMap) != JsonSerializer.Serialize(afterMap) ||
            oldBytes <= newBytes ||
            afterMap.Comparer != StringComparer.OrdinalIgnoreCase)
            throw new InvalidOperationException("AI workload memory or persisted baselines changed.");

        return $"AI_SMART_WORKLOAD_MAP_REUSE_OK samples={rounds} " +
            $"oldAllocB={oldBytes} newAllocB={newBytes} " +
            $"oldMs={oldMs:F3} newMs={newMs:F3} " +
            "learningIdentical=true jsonIdentical=true caseInsensitive=true writes=0";
    }
}

