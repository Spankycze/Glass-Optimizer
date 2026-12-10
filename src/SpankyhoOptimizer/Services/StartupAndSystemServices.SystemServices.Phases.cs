using System;

using System.Collections.Generic;

using System.Diagnostics;

using System.IO;

using System.Linq;

using System.Globalization;

using System.Text.RegularExpressions;

using System.Threading;

using System.Threading.Tasks;

using Microsoft.Win32;


namespace SpankyhoOptimizer.Services;

public static partial class GhostUsbService

{

    public static IReadOnlyList<string>? TryGetFreshSnapshotPhase()
    {
        lock (CacheLock)

        {

            if (_cache != null && DateTime.UtcNow - _cacheAt < CacheTtl)

                return _cache;

        }


        if (PersistentHardwareCacheService.TryReadMachineStable<string[]>(

                PersistentCacheKey, CacheTtl, out var persisted) &&

            persisted != null)

        {

            lock (CacheLock)

            {

                _cache = persisted;

                _cacheAt = DateTime.UtcNow;

            }

            LogService.Info("performance", $"GHOST_USB_PERSISTENT_HIT count={persisted.Length}");

            return persisted;

        }


        return null;
    }
}

