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
    private static async Task<IReadOnlyList<StartupEntry>> LoadAsync(bool forceTaskSchedulerRefresh, int generation)
    {
        Interlocked.Increment(ref _loadCount);
        var perf = Stopwatch.StartNew();

        // Registry/startup-folder inventory and Task Scheduler enumeration are independent.
        // Start both together so cold Startup inventory pays max(local, tasks), not local + tasks.
        var schedulerPerf = Stopwatch.StartNew();
        var scheduledTask = new TaskSchedulerService().GetAsync(forceTaskSchedulerRefresh);
        var localPerf = Stopwatch.StartNew();
        var localTask = Task.Run(() =>
        {
            var local = new List<StartupEntry>();
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    foreach (var path in RunPaths)
                    {
                        ReadKey(local, hive, view, path, true);
                        ReadKey(local, hive, view, path + DisabledSuffix, false);
                    }

            ReadStartupFolder(local, Environment.GetFolderPath(Environment.SpecialFolder.Startup));
            ReadStartupFolder(local, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
            return local;
        });

        var result = await localTask.ConfigureAwait(false);
        long localMs = localPerf.ElapsedMilliseconds;
        long taskMs = 0;

        try
        {
            var tasks = await scheduledTask.ConfigureAwait(false);
            taskMs = schedulerPerf.ElapsedMilliseconds;
            foreach (var task in tasks)
            {
                if (!task.StartupTrigger) continue;
                bool canToggle = !task.Enabled || TaskSafetyService.CanDisable(task.Path);
                string command = string.IsNullOrWhiteSpace(task.Executable) ? task.Path : task.Executable;
                result.Add(new StartupEntry(
                    $"task|{task.Path}", task.Name, command, RegistryHive.CurrentUser, string.Empty, task.Enabled,
                    "Task Scheduler", task.Executable, "ScheduledTask", task.Path, canToggle));
            }
        }
        catch (Exception ex)
        {
            taskMs = schedulerPerf.ElapsedMilliseconds;
            LogService.Error("startup", "Startup scheduled-task inventory failed", ex);
        }

        var finalizePerf = Stopwatch.StartNew();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<StartupEntry>(result.Count);
        foreach (var item in result)
        {
            if (seenIds.Add(item.Id))
                unique.Add(item);
        }
        unique.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        StartupEntry[] final = unique.ToArray();
        long finalizeMs = finalizePerf.ElapsedMilliseconds;

        bool publish;
        lock (CacheLock)
        {
            publish = generation == _cacheGeneration;
            if (publish)
            {
                _cache = final;
                _cacheAt = DateTime.UtcNow;
                _displayCache = final;
                _displayCacheNeedsRefresh = false;
                _cacheNeedsBackgroundRefresh = false;
            }
            if (_flightGeneration == generation)
                _flight = null;
        }

        if (publish)
        {
            // The sorted inventory is already a newly owned array. Reuse it for
            // persistence/delta rather than allocating and copying every entry again.
            StartupEntry[] persistedFinal = final;
            var delta = ComputeDelta(persistedFinal);
            int deltaRevision;
            lock (CacheLock)
            {
                // An invalidation may occur while comparing the inventory.
                // Never publish an obsolete delta or queue a stale disk write.
                if (generation != _cacheGeneration)
                    return final;
                _lastDelta = delta;
                _deltaBaselineCache = persistedFinal;
                _deltaBaselineLoaded = true;
                deltaRevision = ++_deltaWriteRevision;
            }

            LogService.Info("startup", $"STARTUP_DELTA added={delta.Added} removed={delta.Removed} changed={delta.Changed}");

            // The primary snapshot is part of GetAsync's contract: callers may clear
            // memory immediately and still expect persistent hydration to work.
            // Avoid rewriting identical JSON on ordinary refreshes.
            lock (CacheLock)
            {
                // Commit atomically with InvalidateCache: an older completed
                // inventory must not recreate the persistent file after a
                // newer startup configuration invalidated it.
                if (generation == _cacheGeneration &&
                    !(_primaryPersistentSnapshotCache is { Length: > 0 } previousPrimary &&
                      previousPrimary.SequenceEqual(persistedFinal)) &&
                    UserScopedCacheService.TryWrite(PersistentSnapshotKey, persistedFinal))
                    _primaryPersistentSnapshotCache = persistedFinal;
            }

            // Delta baseline is only needed by the next inventory pass. Commit
            // off-thread, but serialize writes and reject superseded revisions:
            // ThreadPool callbacks are not guaranteed to execute in FIFO order.
            _ = ThreadPool.QueueUserWorkItem(_ =>
            {
                    try
                    {
                        lock (DeltaWriteGate)
                        {
                            DateTime now = DateTime.UtcNow;
                            bool needsWrite;
                            lock (CacheLock)
                            {
                                needsWrite = generation == _cacheGeneration &&
                                    deltaRevision == _deltaWriteRevision &&
                                    ShouldPersistDeltaBaseline(_lastCommittedDeltaBaseline,
                                        persistedFinal, _lastCommittedDeltaUtc, now);
                            }
                            if (!needsWrite) return;

                            // Only successfully committed snapshots can suppress
                            // later writes. An I/O failure must leave retry open.
                            if (!UserScopedCacheService.TryWrite(DeltaBaselineKey, persistedFinal))
                                return;
                            lock (CacheLock)
                            {
                                // Even if a newer revision published DURING this
                                // commit, these are the bytes now on disk. A newer
                                // queued writer must see them and correct the file.
                                _lastCommittedDeltaBaseline = persistedFinal;
                                _lastCommittedDeltaUtc = now;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("startup", "Deferred startup delta baseline persistence failed", ex);
                    }
            });
        }

        LogService.Info("startup", $"STARTUP_INVENTORY_OK total={final.Length} registry={final.Count(x => x.SourceKind == "Registry")} folders={final.Count(x => x.SourceKind == "StartupFolder")} tasks={final.Count(x => x.SourceKind == "ScheduledTask")}");
        LogService.Info("performance", $"STARTUP_INVENTORY_PHASE localMs={localMs} taskMs={taskMs} finalizeMs={finalizeMs} totalMs={perf.ElapsedMilliseconds}");
        return final;
    }


}
