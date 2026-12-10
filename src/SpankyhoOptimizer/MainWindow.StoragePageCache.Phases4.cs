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

    private bool TryAttachStoragePageCachePhase(CancellationToken token, System.Diagnostics.Stopwatch sw, long attachMs, long scheduleMs, long refreshStart)
    {
        RefreshCardsIfTweakRevisionChanged(ref _storagePageRevisionStamp);
        long refreshMs = sw.ElapsedMilliseconds - refreshStart;

        _storagePageCacheUsedAt = DateTime.UtcNow;
        bool stalePanels = DateTime.UtcNow - _storagePanelRefreshAt > TimeSpan.FromSeconds(20);
        if (stalePanels)
        {
            _storagePanelRefreshAt = DateTime.UtcNow;
            if (_storageHealthBody != null)
                SafeTaskService.Forget(LoadStorageHealthAsync(_storageHealthBody, token), "storage", "Cached storage health");
            if (_storageAdvancedBody != null)
                SafeTaskService.Forget(LoadStorageAdvancedAsync(_storageAdvancedBody, token), "storage", "Cached storage advanced");
        }

        long totalMs = sw.ElapsedMilliseconds;
        _storageLastCacheAttachMs = totalMs;
        if (totalMs >= 5)
            LogService.Info("performance",
                $"STORAGE_CACHE_ATTACH_PHASE attachMs={attachMs} scheduleMs={scheduleMs} refreshMs={refreshMs} totalMs={totalMs} stalePanels={stalePanels}");
        return true;
    }
}
