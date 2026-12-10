using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{
    private static readonly object CacheLock = new();
    private static readonly SemaphoreSlim LoadGate = new(1, 1);
    private static readonly SemaphoreSlim BasicLoadGate = new(1, 1);
    private static IReadOnlyList<TaskInfo>? _cache;
    private static DateTime _cacheAt;
    private static IReadOnlyList<TaskInfo>? _basicCache;
    private static DateTime _basicCacheAt;
    private static int _scanCount;
    private static int _basicScanCount;
    private static int _cacheGeneration;
    private static bool _needsBackgroundRefresh;
    private static bool _basicNeedsBackgroundRefresh;
    private const string PersistentCacheKey = "task-scheduler-inventory-v2";
    private const string BasicPersistentCacheKey = "task-scheduler-basic-inventory-v1";
    private static readonly TimeSpan MemoryCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PersistentCacheTtl = TimeSpan.FromMinutes(30);

    public async Task SetEnabledAsync(string path, bool enabled, CancellationToken token = default)
    {
        EnsureTaskMutationAllowed(path, enabled);
        bool dispatched = false;
        try
        {
            dispatched = true;
            if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
            {
                await WorkerClientService.RunAsync<WorkerAck>(
                    "task-set",
                    WorkerPayloads.Encode(new TaskStateChangeRequest(path, enabled)),
                    TimeSpan.FromSeconds(45),
                    token).ConfigureAwait(false);
            }
            else
            {
                await Task.Run(() => TaskSchedulerComService.SetEnabled(path, enabled, token), token).ConfigureAwait(false);
            }
            TaskRuntimeState verified = await Task.Run(() => TaskSchedulerComService.GetRuntimeState(path, token), CancellationToken.None)
                .WaitAsync(token).ConfigureAwait(false);
            if (verified.Enabled != enabled)
                throw new InvalidOperationException($"Task Scheduler read-back nepotvrdil stav {path}. Požadováno={enabled}, skutečnost={verified.Enabled}.");
            LogService.Info("tasks", $"Task state changed and verified via COM/worker: {path}, enabled={enabled}");
            UpdateCachedStates(new[] { (path, enabled) });
        }
        catch
        {
            // Once the change reached the scheduler, every later failure (canceled
            // or failed read-back included) must invalidate both caches; otherwise
            // the UI serves the pre-mutation Enabled state for the whole TTL.
            if (dispatched) InvalidateCache();
            throw;
        }
    }
    public async Task<string[]> SetEnabledBatchAsync(IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token = default)
    {
        // Snapshot and validate ONCE before await/IPC. The caller may own a
        // mutable list; changes after admission must never affect this batch.
        var approved = PrepareTaskMutationBatch(changes);
        if (approved.Length == 0) return Array.Empty<string>();
        bool dispatched = false;
        string[] result = Array.Empty<string>();
        return await SetEnabledBatchAsyncPhase(token, approved, dispatched, result);
    }

    public async Task<bool> GetEnabledAsync(string path, CancellationToken token = default)
    {
        ValidatePath(path);
        // Batch enabled-state detection through the shared basic inventory.
        // A series of direct COM connections measurably increased full-smoke CPU usage.
        var snapshot = TryGetBasicFreshSnapshot() ?? await GetBasicAsync(forceRefresh: false, token);
        return snapshot.FirstOrDefault(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Enabled ?? false;
    }

    private static void ValidatePath(string path)
    {
        if (RustNativeCore.TryReadTaskPathIsValid(path, out bool nativeValid))
        {
            if (!nativeValid)
                throw new ArgumentException("Invalid scheduled task path.", nameof(path));
            return;
        }
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('\\') ||
            path.EndsWith('\\') || path.Contains("\\\\", StringComparison.Ordinal) ||
            path.IndexOfAny(['\0', '\r', '\n']) >= 0 ||
            path.Split('\\', StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment is "." or ".."))
            throw new ArgumentException("Invalid scheduled task path.", nameof(path));
    }

    public static void InvalidateCache()
    {
        lock (CacheLock)
        {
            _cacheGeneration++;
            _cache = null;
            _cacheAt = default;
            _basicCache = null;
            _basicCacheAt = default;
            _needsBackgroundRefresh = false;
            _basicNeedsBackgroundRefresh = false;
            PersistentHardwareCacheService.Remove(PersistentCacheKey);
            PersistentHardwareCacheService.Remove(BasicPersistentCacheKey);
        }
    }
}