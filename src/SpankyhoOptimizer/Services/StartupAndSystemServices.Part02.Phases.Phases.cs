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

    private static bool PublishStartupCachePhase(StartupEntry[] final, int generation)
    {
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
        return publish;
    }

    private static (bool Stale, int DeltaRevision) PublishStartupDeltaPhase(StartupEntry[] final, int generation)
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
                    return (true, 0);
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
        return (false, deltaRevision);
    }

    private static void PublishStartupDeltaBaselinePhase(StartupEntry[] persistedFinal, int deltaRevision, int generation)
    {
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
}

