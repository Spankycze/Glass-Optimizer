using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record HardwareSnapshot(
    OverviewSnapshot Overview,
    GpuDriverInfo? Gpu,
    IReadOnlyList<DeviceInfo> Devices,
    int WindowsBuild,
    DateTime CapturedUtc)
{
    public bool HasClass(string value) => Devices.Any(x => x.Present && x.Class.Contains(value, StringComparison.OrdinalIgnoreCase));
    public bool HasName(string value) => Devices.Any(x => x.Present && x.FriendlyName.Contains(value, StringComparison.OrdinalIgnoreCase));
}

public static partial class HardwareSnapshotService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static HardwareSnapshot? _cache;
    private static DateTime _cacheAt;
    // PnP events can invalidate a snapshot while the asynchronous native scan
    // is still running. Never publish an inventory from an older generation.
    private static readonly object SnapshotLock = new();
    private static long _generation;
    private static int _presentDeviceScanCount;
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PresentDevicesPersistentTtl = TimeSpan.FromHours(2);
    private const string PresentDevicesPersistentKey = "present-devices-v1";
    internal static int PresentDeviceScanCountForDiagnostics => Volatile.Read(ref _presentDeviceScanCount);

    public static async Task<HardwareSnapshot> GetAsync(bool forceRefresh = false, CancellationToken token = default)
    {
        lock (SnapshotLock)
        {
            if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < Ttl)
                return _cache;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Gate.WaitAsync(token).ConfigureAwait(false);
        return await GetAsyncPhase2(forceRefresh, token);
    }

    // An immutable cached Overview task is already completed in most
    // navigations. Return that exact task instead of allocating an async
    // state machine + continuation for each cached Overview entry.
    public static Task<OverviewSnapshot> GetOverviewAsync(bool forceRefresh = false, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Task<OverviewSnapshot> snapshot = SystemInfoService.GetSnapshotAsync(forceRefresh);
        if (snapshot.IsCompletedSuccessfully)
        {
            // Preserve the previous API contract: a cancellation occurring
            // after the initial check but before completed-task return wins.
            token.ThrowIfCancellationRequested();
            return snapshot;
        }
        return AwaitOverviewSnapshotAsync(snapshot, token);
    }

    private static async Task<OverviewSnapshot> AwaitOverviewSnapshotAsync(
        Task<OverviewSnapshot> snapshot, CancellationToken token)
    {
        OverviewSnapshot value = await snapshot.WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return value;
    }

    public static Task<HardwareSnapshot> GetAsync(CancellationToken token) => GetAsync(false, token);

    private static async Task<IReadOnlyList<DeviceInfo>> GetPresentDevicesAsync(bool forceRefresh, long generation, CancellationToken token)
    {
        return await GetPresentDevicesAsyncPhase(forceRefresh, generation, token);
    }

    public static void TrimMemoryCache()
    {
        // A memory-only trim is not a PnP event. The stable on-disk inventory
        // remains reusable, while publication stays serialized with readers.
        lock (SnapshotLock)
        {
            _cache = null;
            _cacheAt = default;
        }
    }

    internal static async Task RunMemoryTrimPersistentCacheSmokeAsync(CancellationToken token)
    {
        await RunMemoryTrimPersistentCacheSmokeAsyncPhase(token);
    }

    public static void InvalidateVolatile() => InvalidateVolatile(true);

    public static void InvalidateVolatile(bool dropPersistentDevices)
    {
        lock (SnapshotLock)
        {
            _generation++;
            _cache = null;
            _cacheAt = default;
            if (dropPersistentDevices)
                PersistentHardwareCacheService.Remove(PresentDevicesPersistentKey);
            // Keep SystemInfo's dynamic cache invalidation in the same
            // publication barrier as the device generation transition.
            SystemInfoService.InvalidateDynamic();
        }
    }

    public static void Invalidate()
    {
        lock (SnapshotLock)
        {
            _generation++;
            _cache = null;
            _cacheAt = default;
            PersistentHardwareCacheService.Remove(PresentDevicesPersistentKey);
            SystemInfoService.Invalidate();
        }
    }
}
