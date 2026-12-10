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

    public static IReadOnlyList<StartupEntry>? TryGetFreshSnapshotPhase2(int generation, StartupEntry[]? persisted)
    {
        if (persisted != null)
        {
            lock (CacheLock)
            {
                // Disk hydration may have overlapped a startup mutation.
                // Reject the old result, not just its cache publication.
                if (generation != _cacheGeneration)
                    return null;
                SeedPublisherCacheFromSnapshot(persisted);
                _cache = persisted;
                _cacheAt = DateTime.UtcNow;
                _displayCache = persisted;
                _displayCacheNeedsRefresh = true;
                _cacheNeedsBackgroundRefresh = true;
                _primaryPersistentSnapshotCache = persisted;
            }
            LogService.Info("startup", $"STARTUP_PERSISTENT_HIT count={persisted.Length}");
            return persisted;
        }

        return null;
    }
}
