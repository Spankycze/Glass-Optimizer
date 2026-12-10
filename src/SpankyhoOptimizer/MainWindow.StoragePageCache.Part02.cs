using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal async Task RunStorageToolsCacheSmokeAsync()
    {
        InvalidateStoragePageCache();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("storage");
        long foregroundMs = sw.ElapsedMilliseconds;
        if (_storageToolsCard != null)
            throw new InvalidOperationException("Storage actions were constructed in foreground navigation instead of a deferred batch.");
        if (foregroundMs > 35)
        {
            long firstForegroundMs = foregroundMs;
            await ShowSectionAsync("overview");
            await Task.Delay(100);
            InvalidateStoragePageCache();
            sw.Restart();
            await ShowSectionAsync("storage");
            foregroundMs = sw.ElapsedMilliseconds;
            LogService.Info("performance", $"STORAGE_FOREGROUND_RETRY firstMs={firstForegroundMs} retryMs={foregroundMs}");
            if (foregroundMs > 35)
                throw new InvalidOperationException($"Storage foreground render too slow after retry: first={firstForegroundMs} ms retry={foregroundMs} ms.");
        }

        int expectedTweaks = _tweaks.Count;
        for (int i = 0; i < 80 &&
             (_storageToolsRow == null ||
              _storageActionsHost?.Children.Count != 1 ||
              (_storageSnapshotShellHost?.Children.Count ?? 0) == 0 ||
              CountClassicTweakCards(_storageTweakHost) < expectedTweaks ||
              _storagePageCache == null); i++)
            await Task.Delay(25);

        if (_storageToolsRow == null)
            throw new InvalidOperationException("Storage tools row did not materialize.");
        if ((_storageSnapshotShellHost?.Children.Count ?? 0) == 0)
            throw new InvalidOperationException("Storage snapshot shell did not materialize.");
        int actualTweaks = CountClassicTweakCards(_storageTweakHost);
        if (expectedTweaks != 4 || actualTweaks != expectedTweaks)
            throw new InvalidOperationException($"Storage deferred tweak cards incomplete: expected={expectedTweaks} actual={actualTweaks}.");
        if (_storagePageCache == null)
            throw new InvalidOperationException("Storage page cache was not captured.");

        if (_storageActionsHost?.Children.Count != 1 || _storageToolsCard == null ||
            !_storageActionsHost.Children.Contains(_storageToolsCard))
            throw new InvalidOperationException("Storage deferred actions did not materialize exactly once.");

        var row = _storageToolsRow;
        var toolsCard = _storageToolsCard;
        var snapshotHost = _storageSnapshotShellHost;
        var tweakHost = _storageTweakHost;
        await ShowSectionAsync("overview");
        var attachSw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("storage");
        long navigationMs = attachSw.ElapsedMilliseconds;
        long cacheAttachMs = _storageLastCacheAttachMs;

        bool toolsCardReattached = toolsCard != null && _storageActionsHost != null &&
            ContentStack.Children.Contains(_storageActionsHost) &&
            _storageActionsHost.Children.Contains(toolsCard);
        if (!toolsCardReattached ||
            !ReferenceEquals(_storageToolsRow, row) ||
            !ReferenceEquals(_storageToolsCard, toolsCard) ||
            !ReferenceEquals(_storageSnapshotShellHost, snapshotHost) ||
            !ReferenceEquals(_storageTweakHost, tweakHost))
            throw new InvalidOperationException("Storage cached dashboard/deferred hosts were rebuilt instead of reattached.");
        if ((_storageSnapshotShellHost?.Children.Count ?? 0) == 0 ||
            CountClassicTweakCards(_storageTweakHost) != expectedTweaks)
            throw new InvalidOperationException("Storage cached deferred content was not preserved after reattach.");
        if (cacheAttachMs > 10)
            throw new InvalidOperationException($"Storage cache attach itself too slow: {cacheAttachMs} ms.");
        if (navigationMs > 75)
            throw new InvalidOperationException($"Storage cached navigation unexpectedly slow: {navigationMs} ms.");

        // Supersede a queued batch before the dispatcher can run it, then create
        // a new host. The old callback must neither populate it nor clear its ticket.
        await ShowSectionAsync("overview");
        InvalidateStoragePageCache();
        await ShowSectionAsync("storage");
        var staleActionsHost = _storageActionsHost!;
        await ShowSectionAsync("overview");
        InvalidateStoragePageCache();
        await ShowSectionAsync("storage");
        var freshActionsHost = _storageActionsHost!;
        for (int i = 0; i < 80 && freshActionsHost.Children.Count == 0; i++)
            await Task.Delay(25);
        if (staleActionsHost.Children.Count != 0 || freshActionsHost.Children.Count != 1 ||
            !ReferenceEquals(_storageActionsHost, freshActionsHost) ||
            _storageToolsCard == null || !freshActionsHost.Children.Contains(_storageToolsCard))
            throw new InvalidOperationException("Storage actions stale-load guard or fresh scheduling failed.");

        // Keep a not-yet-materialized host in the real page cache, then return
        // before its cancelled low-priority callback runs. Reuse must reschedule.
        await ShowSectionAsync("overview");
        InvalidateStoragePageCache();
        await ShowSectionAsync("storage");
        var reusedActionsHost = _storageActionsHost!;
        if (reusedActionsHost.Children.Count != 0)
            throw new InvalidOperationException("Storage cached-empty-host test did not start before the queued batch.");
        CaptureStoragePageCache();
        for (int i = 0; i < 2; i++)
        {
            await ShowSectionAsync("overview");
            await ShowSectionAsync("storage");
            if (!ReferenceEquals(_storageActionsHost, reusedActionsHost))
                throw new InvalidOperationException("Storage cached-empty-host test rebuilt its host.");
        }
        for (int i = 0; i < 80 && reusedActionsHost.Children.Count == 0; i++)
            await Task.Delay(25);
        if (reusedActionsHost.Children.Count != 1 || _storageToolsCard == null ||
            !reusedActionsHost.Children.Contains(_storageToolsCard))
            throw new InvalidOperationException("Storage cached empty actions host did not resume after superseded navigation.");
        await Task.Delay(100);
        if (reusedActionsHost.Children.Count != 1)
            throw new InvalidOperationException("Storage cached actions duplicated after stale callbacks drained.");

        await RunStorageDeferredResumeSmokeAsync();
        await RunStorageSnapshotResumeSmokeAsync();

        LogService.Info("performance",
            $"STORAGE_TOOLS_CACHE_SMOKE_OK foregroundMs={foregroundMs} cacheAttachMs={cacheAttachMs} navigationMs={navigationMs} tweaks={actualTweaks} reattached=true deferredActions=true staleActionsGuard=true cachedEmptyResume=true duplicateGuard=true");
    }


}
