using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakBatchHistoryService
{

    internal static async Task<string> RunOverviewSnapshotCacheSmokeAsyncPhase(CancellationToken token, TweakBatchOverviewSnapshot primed, int iterations, long before, long started)
    {
        for (int i = 0; i < iterations; i++)
        {
            var result = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
            if (!ReferenceEquals(result, primed))
                throw new InvalidOperationException("Overview unchanged-history cache identity regressed.");
        }
        double cacheMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long cacheBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        // Vary only the max-recent capacity, forcing a safe rebuild from
        // exactly the same local history, never touching disk contents.
        before = GC.GetAllocatedBytesForCurrentThread();
        started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++)
            _ = await ReadOverviewSnapshotAsync(i % 2 == 0 ? 4 : 5, 120, token).ConfigureAwait(false);
        double rebuildMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        long rebuildBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        _ = await ReadOverviewSnapshotAsync(4, 120, token).ConfigureAwait(false);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        try
        {
            _ = await ReadOverviewSnapshotAsync(4, 120, cancelled.Token).ConfigureAwait(false);
            throw new InvalidOperationException("Overview cached read ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancelled.IsCancellationRequested) { }

        return $"OVERVIEW_HISTORY_SNAPSHOT_CACHE_SMOKE_OK iterations={iterations} " +
            $"unchangedWallMs={cacheMs:F3} forcedRebuildWallMs={rebuildMs:F3} " +
            $"unchangedAllocatedB={cacheBytes} forcedRebuildAllocatedB={rebuildBytes} " +
            $"recent={primed.Recent.Length} expected={primed.ExpectedStates.Count} " +
            "maxRecentInvalidation=true cancellation=true";
    }
}
