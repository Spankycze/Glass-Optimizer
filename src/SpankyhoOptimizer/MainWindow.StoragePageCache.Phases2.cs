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

    private void InvalidateStoragePageCachePhase()
    {
        _storageSnapshotShellQueuedGeneration = 0;
        _storageSnapshotBody = null;
        _storageSnapshotReady = false;
        _storageSnapshotLoadGeneration = 0;
        _storageTweakHost = null;
        _storageTweakQueuedGeneration = 0;
        _storageTweakNextIndex = 0;
        _storageToolsCard = null;
        _storageActionsHost = null;
        _storageActionsQueuedHost = null;
        _storageActionsQueuedGeneration = 0;
        _storageToolsRow = null;
        _storageMaintenanceCard = null;
        _storageOptimizationAdvisorCard = null;
        _storageOptimizationAdvisorRefresh = null;
        _storageToolsQueuedGeneration = 0;
        _storageHealthBody = null;
        _storageAdvancedBody = null;
        _storagePanelRefreshAt = default;
        _storagePageCacheUsedAt = default;
        _storagePageRevisionStamp = 0;
        _storageLastCacheAttachMs = 0;
    }
}
