using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal void RunBackingCacheTrimSmokePhase()
    {
        var deferred = _deferredVirtualStates["system"];
        deferred.RowTemplate = UiResourceService.Get<Microsoft.UI.Xaml.DataTemplate>("TweakVirtualRowTemplate");
        deferred.Groups.Enqueue(new DeferredVirtualGroup(
            new Microsoft.UI.Xaml.Controls.StackPanel(),
            "SMOKE",
            new System.Collections.Generic.List<TweakVirtualRowViewModel> { TweakVirtualRowViewModel.Header("SMOKE") }));
        deferred.BatchQueued = true;
        ClearVirtualTweakRows();
        if (deferred.Groups.Count != 0 || deferred.RowTemplate != null || deferred.BatchQueued)
            throw new InvalidOperationException("Deferred virtual UI references survived ClearVirtualTweakRows.");

        InvalidateDebloatPageCache();
        InvalidateComponentsPageCache();
        InvalidateGpuPageCache(includeStaticShell: true);
        InvalidateStoragePageCache(includeStaticShell: true);
        InvalidateNetworkPageCache();
        InvalidateStartupPageCache();
        InvalidateMemoryRecommendedPanel();
        if (_debloatRowsCache != null || _debloatRowsSnapshot != null || _taskRowsCache != null || _taskRowsSnapshot != null ||
            _gpuInstalledText != null || _gpuOfficialText != null || _gpuCommunityText != null || _gpuDriverStatus != null ||
            _gpuUpdateBadge != null || _gpuToolsCard != null || _gpuStatsShell != null ||
            _gpuNameTile != null || _gpuDriverTile != null || _gpuDriverCenterTile != null || _storageToolsCard != null ||
            _storageStaticHero != null || _storageStaticMetrics != null || _startupVirtualList != null ||
            _driverRows != null || _driverVirtualList != null ||
            _componentsContextCard != null || _memoryRecommendedPanel != null || _networkAdvancedBody != null)
            throw new InvalidOperationException("Backing UI/cache trim failed.");
        LogService.Info("BACKING_CACHE_TRIM_SMOKE_OK");
    }
}
