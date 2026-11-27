using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal readonly record struct ActivityProcessEntry(string Name, int Id, long Mb);

// Small read-only process snapshot for the Activity screen. Independent
// navigations share one scan and never retain Process/Win32 handles.
internal static class ActivityProcessSnapshotService
{
    private static readonly object Gate = new();
    private static ActivityProcessEntry[]? _cached;
    private static long _cachedAtTimestamp;
    private static Task<ActivityProcessEntry[]>? _flight;
    private static int _generation;
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(3);
    private const int TopCount = RustNativeCore.ActivityProcessSnapshotTopCount;

    internal static Task<ActivityProcessEntry[]> GetAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        lock (Gate)
        {
            if (_cached != null && IsCacheFresh(
                    _cachedAtTimestamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency))
                return Task.FromResult(_cached);
            if (_flight is { IsCompleted: false })
                return _flight.WaitAsync(token);

            int generation = _generation;
            Task<ActivityProcessEntry[]> created = Task.Run(Capture);
            _flight = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                lock (Gate)
                {
                    if (!ReferenceEquals(_flight, created)) return;
                    if (generation == _generation && t.IsCompletedSuccessfully)
                    {
                        _cached = t.Result;
                        _cachedAtTimestamp = Stopwatch.GetTimestamp();
                    }
                    _flight = null;
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return created.WaitAsync(token);
        }
    }

    internal static void Invalidate()
    {
        lock (Gate)
        {
            ++_generation;
            _cached = null;
            _cachedAtTimestamp = 0;
            _flight = null;
        }
    }

    // Monotonic cache lifetime is independent of Windows wall-clock edits.
    // A backwards clock correction must never make an old process list fresh.
    internal static bool IsCacheFresh(long capturedAt, long now, long frequency) =>
        capturedAt > 0 && now >= capturedAt && frequency > 0 &&
        (double)(now - capturedAt) / frequency < Ttl.TotalSeconds;

    private static ActivityProcessEntry[] Capture()
    {
        IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? native =
            RustNativeCore.TryGetTopWorkingSetSnapshot();
        if (native == null)
            throw new InvalidOperationException("NativeCore process inventory is unavailable.");
        // Native mode 4 already returns the stable top 30 in descending order.
        var output = new ActivityProcessEntry[Math.Min(native.Count, TopCount)];
        for (int i = 0; i < output.Length; i++)
        {
            var process = native[i];
            output[i] = new ActivityProcessEntry(
                process.Name, process.Id, process.WorkingSetBytes / 1048576);
        }
        return output;
    }

    internal static async Task RunCacheSmokeAsync()
    {
        Invalidate();
        var first = GetAsync();
        var second = GetAsync();
        await Task.WhenAll(first, second).ConfigureAwait(false);
        if (!ReferenceEquals(first.Result, second.Result) ||
            !ReferenceEquals(first.Result, await GetAsync().ConfigureAwait(false)))
            throw new InvalidOperationException("Activity snapshot coalescing/cache missed.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool honored = false;
        try { _ = await GetAsync(cancelled.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { honored = true; }
        if (!honored)
            throw new InvalidOperationException("Activity snapshot cache ignored cancellation.");
        Invalidate();
        var refreshed = await GetAsync().ConfigureAwait(false);
        if (ReferenceEquals(first.Result, refreshed) || refreshed.Length > TopCount)
            throw new InvalidOperationException("Activity explicit refresh returned stale or oversized result.");
        LogService.Info("performance",
            $"ACTIVITY_SNAPSHOT_CACHE_SMOKE_OK entries={refreshed.Length} singleFlight=true ttlSeconds=3 cancelled=true invalidated=true");
    }

}
