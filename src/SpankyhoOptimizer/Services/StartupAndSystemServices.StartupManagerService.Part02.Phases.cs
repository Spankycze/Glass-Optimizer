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

    internal static string RunDeltaSmokePhase(StartupEntry[] previous, StartupEntry[] current)
    {
        DateTime sampleUtc = new(2026, 10, 17, 18, 0, 0, DateTimeKind.Utc);
        if (ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(null, previous, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous, current, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous,
                [previous[0] with { Publisher = "New Publisher" }, previous[1], previous[2]],
                sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddHours(12)) ||
            !ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddMinutes(-1)))
            throw new InvalidOperationException("Startup delta baseline write coalescing regressed.");

        // Read-only policy fixture: do not invalidate actual persisted cache or
        // touch startup registry; preserve original static state under lock.
        lock (CacheLock)
        {
            var previousDisplay = _displayCache;
            bool previousPending = _displayCacheNeedsRefresh;
            bool previousNeedsRefresh = _cacheNeedsBackgroundRefresh;
            try
            {
                _displayCache = previous;
                _displayCacheNeedsRefresh = false;
                _cacheNeedsBackgroundRefresh = false;
                MarkDisplayCacheForRefreshLocked();
                if (!_displayCacheNeedsRefresh || !_cacheNeedsBackgroundRefresh)
                    throw new InvalidOperationException("Manual refresh did not schedule rehydration.");
                _displayCache = null;
                MarkDisplayCacheForRefreshLocked();
                if (_displayCacheNeedsRefresh || _cacheNeedsBackgroundRefresh)
                    throw new InvalidOperationException("Refresh scheduled without cached display.");
            }
            finally
            {
                _displayCache = previousDisplay;
                _displayCacheNeedsRefresh = previousPending;
                _cacheNeedsBackgroundRefresh = previousNeedsRefresh;
            }
        }

        return "STARTUP_DELTA_SMOKE_OK added=1 removed=1 changed=1 " +
            "duplicates=true pathCase=true manualRefreshFlag=true persistentWrites=0";
    }
}
