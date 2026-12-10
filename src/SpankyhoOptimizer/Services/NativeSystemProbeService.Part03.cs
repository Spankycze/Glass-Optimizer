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
        lock (ProbeCacheLock)
            if (_storageProbeCache != null && DateTime.UtcNow - _storageProbeAt < TimeSpan.FromSeconds(60)) return _storageProbeCache;
        var result = new List<NativeDiskProbe>();
        var phase = System.Diagnostics.Stopwatch.StartNew();

        Dictionary<string, (string Provider, string Version)> drivers = null!;
        Dictionary<uint, double?> temperatures = new();
        bool? trim = null;
        var disks = new List<(uint Index, string Name, string Media, string Bus, string Status, double SizeGb, string Firmware, string Pnp)>();
        long driverMs = 0;
        long temperatureMs = 0;
        long trimMs = 0;
        long diskMs = 0;

        Parallel.Invoke(
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                drivers = ReadDiskDrivers();
                driverMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var sample in ReadStorageTemperatures())
                    temperatures[sample.Key] = sample.Value;
                temperatureMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                trim = ReadTrimState();
                trimMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var native = RustNativeCore.TryGetPhysicalDiskSnapshot();
                    if (native is null)
                        throw new InvalidOperationException("Native physical disk snapshot unavailable.");
                    foreach (var x in native)
                    {
                        string name = x.Model;
                        string pnp = x.Pnp;
                        string bus = x.Bus;
                        string media = bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase)
                            ? "SSD"
                            : "Disk";
                        string status = x.Status;
                        disks.Add((
                            x.Index,
                            name,
                            media,
                            bus,
                            status,
                            x.SizeBytes / 1024d / 1024d / 1024d,
                            x.Firmware,
                            pnp));
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("Native storage disk inventory failed", ex);
                }
                diskMs = sw.ElapsedMilliseconds;
            });

        long prepWallMs = phase.ElapsedMilliseconds;
        long mergeStartMs = phase.ElapsedMilliseconds;
        foreach (var disk in disks)
        {
            var driver = drivers.TryGetValue(disk.Pnp, out var exactDriver)
                ? exactDriver
                : (Provider: string.Empty, Version: string.Empty);
            double? temperature = temperatures.TryGetValue(disk.Index, out var mappedTemperature)
                ? mappedTemperature
                : null;
            if (temperature <= 0) temperature = null;
            result.Add(new NativeDiskProbe(
                disk.Name,
                disk.Media,
                disk.Bus,
                disk.Status == "OK" ? "Healthy" : disk.Status,
                disk.Status,
                disk.SizeGb,
                0,
                driver.Provider,
                driver.Version,
                disk.Firmware,
                temperature,
                trim));
        }
        long mergeMs = phase.ElapsedMilliseconds - mergeStartMs;
        var committed = result.ToArray();
        // Return the local, not the field: an invalidation landing between the
        // lock release and a field re-read would hand null out of a
        // non-nullable ReadStorage and the storage page dereferences it.
        lock (ProbeCacheLock) { _storageProbeCache = committed; _storageProbeAt = DateTime.UtcNow; }
        return committed;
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
