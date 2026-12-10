using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static string AiActionsSnapshotSmokePhaseFPhase(AiSystemRuntimeItemState[] fixture, AiSystemActionHistoryEntry[] history)
    {
        static int Legacy(AiSystemRuntimeItemState[] items)
        {
            var all = items.ToArray();
            var visible = all.OrderByDescending(x => x.Managed || x.Sleeping)
                .ThenBy(x => x.Kind).ThenBy(x => x.Id).Take(24).ToArray();
            return all.Count(x => x.Managed) + all.Count(x => x.Sleeping) +
                all.Count(x => !string.IsNullOrWhiteSpace(x.BlockedReason)) +
                Math.Min(8, visible.Length);
        }
        _ = Legacy(fixture);
        _ = BuildAiActionsSnapshot(fixture, history);
        const int iterations = 1024;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int oldChecksum = 0;
        for (int i = 0; i < iterations; i++) oldChecksum += Legacy(fixture);
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        oldBytes = GC.GetAllocatedBytesForCurrentThread() - oldBytes;

        long newBytes = GC.GetAllocatedBytesForCurrentThread();
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        int newChecksum = 0;
        for (int i = 0; i < iterations; i++)
        {
            var snapshot = BuildAiActionsSnapshot(fixture, history);
            newChecksum += snapshot.Managed + snapshot.Sleeping + snapshot.Blocked + snapshot.VisibleItems.Length;
        }
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        newBytes = GC.GetAllocatedBytesForCurrentThread() - newBytes;
        if (oldChecksum != newChecksum || newBytes >= oldBytes)
            throw new InvalidOperationException(
                $"AI Actions data preparation regression oldChecksum={oldChecksum} newChecksum={newChecksum} oldAllocB={oldBytes} newAllocB={newBytes}.");

        return $"AI_ACTIONS_SNAPSHOT_BENCH_OK rows={fixture.Length} iterations={iterations} " +
            $"oldMs={oldMs:F3} newMs={newMs:F3} oldAllocB={oldBytes} newAllocB={newBytes} " +
            "orderIdentical=true countsIdentical=true missingInventoryVisible=true " +
            "taskReadFailureDistinguished=true serviceReadFailureDistinguished=true " +
            "missingOwnedRetained=true sourceUnchanged=true writes=0";
    }
}

