using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    private static readonly object CacheLock = new();
    private static IReadOnlyList<StartupEntry>? _cache;
    private static DateTime _cacheAt;
    private static IReadOnlyList<StartupEntry>? _displayCache;
    private static bool _displayCacheNeedsRefresh;
    private static StartupEntry[]? _primaryPersistentSnapshotCache;
    private static Task<IReadOnlyList<StartupEntry>>? _flight;
    private static int _cacheGeneration;
    private static int _flightGeneration = -1;
    private static int _loadCount;
    private static bool _cacheNeedsBackgroundRefresh;
    private static readonly TimeSpan PersistentSnapshotTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DisplaySnapshotTtl = TimeSpan.FromMinutes(30);
    private const string PersistentSnapshotKey = "startup-inventory-v1";
    private const string DeltaBaselineKey = "startup-inventory-delta-baseline-v1";
    private static StartupInventoryDelta _lastDelta = new(0, 0, 0);
    private static StartupEntry[]? _deltaBaselineCache;
    private static bool _deltaBaselineLoaded;
    // The delta baseline is persisted off the inventory critical path.
    // Serialize commits and skip identical snapshots; otherwise queued writes
    // can finish out of order and leave a stale baseline on disk.
    private static readonly object DeltaWriteGate = new();
    private static StartupEntry[]? _lastCommittedDeltaBaseline;
    private static DateTime _lastCommittedDeltaUtc;
    private static int _deltaWriteRevision;
    private static readonly TimeSpan DeltaBaselineRefreshInterval = TimeSpan.FromHours(12);
    private static readonly Dictionary<string, string> PublisherCache = new(StringComparer.OrdinalIgnoreCase);
    private const string DisabledSuffix = "\\SpankyhoDisabled";
    private static readonly string[] RunPaths =
    {
        "Software\\Microsoft\\Windows\\CurrentVersion\\Run",
        "Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce"
    };

    // Dedicated small AI inventory: automatic writes are intentionally
    // limited to HKCU Run + our reversible disabled partner, in both views.
    // Do not enumerate Task Scheduler, HKLM, folders or publisher caches of
    // unrelated startup entries on every AI evaluation.
    internal static Task<IReadOnlyList<StartupEntry>> GetAiUserRunAsync(
        CancellationToken token) =>
        Task.Run<IReadOnlyList<StartupEntry>>(() =>
        {
            var rows = new List<StartupEntry>();
            foreach (RegistryView view in new[]
                { RegistryView.Registry64, RegistryView.Registry32 })
            {
                token.ThrowIfCancellationRequested();
                ReadKey(rows, RegistryHive.CurrentUser, view, RunPaths[0],
                    true, includePublisher: false);
                ReadKey(rows, RegistryHive.CurrentUser, view,
                    RunPaths[0] + DisabledSuffix, false, includePublisher: false);
            }
            return rows;
        }, token);

    public static Task<IReadOnlyList<StartupEntry>> GetAsync(
        bool forceRefresh = false,
        bool forceTaskSchedulerRefresh = false)
    {
        lock (CacheLock)
        {
            // The caller, potentially the WinUI dispatcher, must only touch
            // the in-memory cache. JSON disk hydration belongs to the shared
            // worker flight, not the synchronous GetAsync prelude.
            if (!forceRefresh && _cache != null && DateTime.UtcNow - _cacheAt < TimeSpan.FromMinutes(2))
                return Task.FromResult(_cache);
            if (_flight != null && !_flight.IsCompleted && _flightGeneration == _cacheGeneration)
                return _flight;

            int generation = _cacheGeneration;
            _flightGeneration = generation;
            _flight = Task.Run(async () =>
            {
                if (!forceRefresh)
                {
                    var persisted = TryReadPersistentSnapshot();
                    if (persisted != null)
                    {
                        lock (CacheLock)
                        {
                            // A manual startup edit may invalidate the cache
                            // while JSON is being read. Reject that old file
                            // rather than restoring stale enabled states.
                            if (generation == _cacheGeneration)
                            {
                                SeedPublisherCacheFromSnapshot(persisted);
                                _cache = persisted;
                                _cacheAt = DateTime.UtcNow;
                                _displayCache = persisted;
                                _displayCacheNeedsRefresh = true;
                                _cacheNeedsBackgroundRefresh = true;
                                _primaryPersistentSnapshotCache = persisted;
                                LogService.Info("startup", $"STARTUP_PERSISTENT_HIT count={persisted.Length} via=async");
                                return (IReadOnlyList<StartupEntry>)persisted;
                            }
                        }
                    }
                }
                return await LoadAsync(forceTaskSchedulerRefresh, generation).ConfigureAwait(false);
            });
            return _flight;
        }
    }


    public static Task<bool> TryWarmDisplaySnapshotAsync(CancellationToken token = default) =>
        Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            return TryGetDisplaySnapshot() != null;
        }, token);

    public static bool NeedsBackgroundRefresh
    {
        get { lock (CacheLock) return _cacheNeedsBackgroundRefresh; }
    }

    internal static int LoadCountForDiagnostics => Volatile.Read(ref _loadCount);


    public static StartupInventoryDelta LastDelta
    {
        get { lock (CacheLock) return _lastDelta; }
    }


}
