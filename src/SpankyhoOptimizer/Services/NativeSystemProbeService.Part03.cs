using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class NativeSystemProbeService
{
    public static IReadOnlyList<NativeDiskProbe> ReadStorage()
    {
        var cache = ReadStorageCachePhase();
        if (cache.Handled) return cache.Value;
        return ReadStorageMergePhase(cache.ResultList, cache.Drivers, cache.Temperatures, cache.Trim, cache.Disks);
    }

    private static Dictionary<uint, double?> ReadStorageTemperatures()
    {
        if (PersistentHardwareCacheService.TryReadMachineStable<DiskTemperatureSample[]>(
                PersistentDiskTemperatureKey, PersistentDiskTemperatureTtl, out var persisted) &&
            persisted != null)
        {
            var cached = new Dictionary<uint, double?>(persisted.Length);
            foreach (var sample in persisted)
                cached.TryAdd(sample.DeviceId, sample.TemperatureC);
            LogService.Info("performance", $"STORAGE_TEMPERATURE_PERSISTENT_HIT count={cached.Count}");
            return cached;
        }

        if (PersistentHardwareCacheService.TryReadMachineStable<DiskTemperatureSample[]>(
                PersistentDiskTemperatureKey, PersistentDiskTemperatureDisplayTtl, out var stale) &&
            stale != null)
        {
            var cached = new Dictionary<uint, double?>(stale.Length);
            foreach (var sample in stale)
                cached.TryAdd(sample.DeviceId, sample.TemperatureC);
            Interlocked.Increment(ref _storageTemperatureStaleHitCount);
            QueueStorageTemperatureRefresh();
            LogService.Info("performance", $"STORAGE_TEMPERATURE_STALE_HIT count={cached.Count} refreshQueued=true");
            return cached;
        }

        QueueStorageTemperatureRefresh();
        LogService.Info("performance", "STORAGE_TEMPERATURE_COLD_DEFERRED refreshQueued=true");
        return EmptyStorageTemperatures;
    }

    // A previous generation's query may still be running after invalidation.
    // Serialize its successor rather than discarding the new refresh request.
    private static Task CreateStorageTemperatureRefreshTask(
        Task? predecessor, int generation, Func<int, Task> refresh)
    {
        return Task.Run(async () =>
        {
            if (predecessor != null)
            {
                // The prior task owns its own exception reporting. A failed
                // or superseded probe must not suppress the new generation.
                try { await predecessor.ConfigureAwait(false); }
                catch { }
            }
            await refresh(generation).ConfigureAwait(false);
        });
    }

    internal static async Task<string> RunStorageTemperatureGenerationSmokeAsync()
    {
        var old = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ReuseStorageTemperatureRefresh(old.Task, pendingGeneration: 4, requestedGeneration: 5))
            throw new InvalidOperationException(
                "An in-flight previous-generation disk temperature refresh suppresses the new refresh.");
        if (!ReuseStorageTemperatureRefresh(old.Task, pendingGeneration: 5, requestedGeneration: 5))
            throw new InvalidOperationException("Same-generation refresh was not coalesced.");

        int executed = 0, observedGeneration = -1;
        Task next = CreateStorageTemperatureRefreshTask(
            old.Task, 5, generation =>
            {
                Interlocked.Increment(ref executed);
                observedGeneration = generation;
                return Task.CompletedTask;
            });
        if (next.IsCompleted || Volatile.Read(ref executed) != 0)
            throw new InvalidOperationException("New-generation disk refresh started before its predecessor finished.");
        old.TrySetResult(true);
        await next.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (Volatile.Read(ref executed) != 1 || observedGeneration != 5)
            throw new InvalidOperationException("Queued disk refresh did not execute exactly once in new generation.");
        return "STORAGE_TEMPERATURE_GENERATION_SMOKE_OK priorGenerationReplaced=true " +
               "sameGenerationCoalesced=true successorSerialized=true hardwareCalls=0";
    }

    private static void QueueStorageTemperatureRefresh()
    {
        lock (StorageTemperatureRefreshLock)
        {
            int generation = Volatile.Read(ref _storageTemperatureGeneration);
            Task? current = _storageTemperatureRefreshTask;
            if (ReuseStorageTemperatureRefresh(
                current, _storageTemperatureRefreshGeneration, generation))
                return;

            Task? predecessor = current is { IsCompleted: false } ? current : null;
            var created = CreateStorageTemperatureRefreshTask(
                predecessor, generation, requested =>
                {
                    _ = ReadStorageTemperaturesFresh(requested);
                    return Task.CompletedTask;
                });
            _storageTemperatureRefreshGeneration = generation;
            _storageTemperatureRefreshTask = created;
            _ = created.ContinueWith(t =>
            {
                if (t.IsFaulted) _ = t.Exception;
                if (t.Status == TaskStatus.RanToCompletion && generation == Volatile.Read(ref _storageTemperatureGeneration))
                {
                    lock (ProbeCacheLock)
                    {
                        _storageProbeCache = null;
                        _storageProbeAt = default;
                    }
                }
                lock (StorageTemperatureRefreshLock)
                    if (ReferenceEquals(_storageTemperatureRefreshTask, created))
                        _storageTemperatureRefreshTask = null;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
