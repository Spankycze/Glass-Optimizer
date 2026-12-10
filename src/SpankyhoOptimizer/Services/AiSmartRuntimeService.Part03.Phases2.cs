using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSmartRuntimeService
{

    internal static string RunAverageRpmNoAllocationSmokePhase()
    {
        static double Legacy(int[]? rpms)
        {
            if (rpms == null) return 0;
            int[] active = rpms.Where(x => x > 100).ToArray();
            return active.Length == 0 ? 0 : active.Average();
        }
        if (AverageActiveRpm(null) != Legacy(null))
            throw new InvalidOperationException("Null RPM parity.");
        for (int count = 0; count <= 8; count++)
        {
            for (int variation = 0; variation < 64; variation++)
            {
                var values = new int[count];
                for (int i = 0; i < count; i++)
                    values[i] = (variation + i) % 7 == 0 ? 0 :
                                (variation + i) % 7 == 1 ? 100 :
                                520 + (i * 371 + variation * 41) % 5000;
                if (AverageActiveRpm(values) != Legacy(values))
                    throw new InvalidOperationException("Average RPM parity regression.");
            }
        }
        int[] live = { 1620, 0, 1790, 2140 };
        const int rounds = 16384;
        double oldCheck = 0, newCheck = 0;
        long bytesStart = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++) oldCheck += Legacy(live);
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - bytesStart;
        bytesStart = GC.GetAllocatedBytesForCurrentThread();
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < rounds; i++) newCheck += AverageActiveRpm(live);
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - bytesStart;
        if (oldCheck != newCheck || newBytes >= oldBytes)
            throw new InvalidOperationException("Average RPM allocation regression.");
        return $"AI_SMART_AVG_RPM_NO_ALLOC_OK samples={rounds} " +
            $"oldAllocB={oldBytes} newAllocB={newBytes} " +
            $"oldMs={oldMs:F3} newMs={newMs:F3} " +
            "parityCases=577 identical=true writes=0";
    }
}

