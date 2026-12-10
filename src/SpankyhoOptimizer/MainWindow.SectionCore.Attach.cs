using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{

    private async Task<bool> AttachSectionPageCacheAsync(string key, CancellationToken token, int generation, Stopwatch navPhase, long storageCatalogMs, string tweakCacheKey)
    {
        if (AttachSectionEarlyPhase(key, token, generation, navPhase, storageCatalogMs, tweakCacheKey)) return true;
        if (key == "network")
        {
            if (TryAttachNetworkPageCache(token, out bool networkPanelsRefreshed))
            {
                bool networkStale = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var networkDetectedAt) || DateTime.UtcNow - networkDetectedAt > TimeSpan.FromSeconds(90);
                if (networkStale)
                {
                    int networkGeneration = generation;
                    var networkTweaks = _tweaks.ToArray();
                    DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    {
                        if (token.IsCancellationRequested || networkGeneration != _navigationGeneration || _section != "network") return;
                        SafeTaskService.Forget(
                            DetectSectionTweaksAndRefreshAsync("network", tweakCacheKey, networkTweaks, token, networkGeneration),
                            "tweaks",
                            "Cached network detect");
                    });
                }
                return true;
            }
            var networkBuild = Stopwatch.StartNew();
            BuildNetworkPerformancePanel(token);
            long networkPerfMs = networkBuild.ElapsedMilliseconds;
            await BuildNetworkTelemetryAsync(token);
            ThrowIfNavigationStale(generation, token);
            long networkShellMs = networkBuild.ElapsedMilliseconds - networkPerfMs;
            BuildNetworkDashboardBody(token);
            long networkDashboardMs = networkBuild.ElapsedMilliseconds - networkPerfMs - networkShellMs;
            await BuildDriverActionsAsync(token);
            ThrowIfNavigationStale(generation, token);
            long networkDriverMs = networkBuild.ElapsedMilliseconds - networkShellMs - networkPerfMs - networkDashboardMs;
            ScheduleNetworkTools(token);
            long networkToolsMs = networkBuild.ElapsedMilliseconds - networkShellMs - networkPerfMs - networkDashboardMs - networkDriverMs;
            CaptureNetworkPageCache();
            if (networkBuild.ElapsedMilliseconds >= 10)
                LogService.Info("performance", $"NETWORK_BUILD shellMs={networkShellMs} perfMs={networkPerfMs} dashboardMs={networkDashboardMs} driverMs={networkDriverMs} toolsMs={networkToolsMs} totalMs={networkBuild.ElapsedMilliseconds}");
        }
        if (key == "storage")
        {
            var storageBuild = Stopwatch.StartNew();
            int storageGeneration = generation;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || storageGeneration != _navigationGeneration || _section != "storage") return;
                SafeTaskService.Forget(BuildStorageHealthAsync(token), "storage", "Storage health");
                SafeTaskService.Forget(BuildStorageAdvancedAsync(token), "storage", "Storage advanced");
            });
            long kickoffMs = storageBuild.ElapsedMilliseconds;
            BuildStorageSnapshot(token);
            BuildWindowsModernizerStoragePanel(token);
            long snapshotMs = storageBuild.ElapsedMilliseconds - kickoffMs;
            if (storageBuild.ElapsedMilliseconds >= 5)
                LogService.Info("performance", $"STORAGE_BUILD kickoffMs={kickoffMs} snapshotMs={snapshotMs} toolsMs=0 totalMs={storageBuild.ElapsedMilliseconds}");
        }
        if (key == "update")
        {
            if (TryAttachUpdatePageCache(token))
                return true;
            await BuildWindowsUpdateCenterAsync(token);
            ThrowIfNavigationStale(generation, token);
        }
        if (key == "ui")
        {
            var uiBuild = Stopwatch.StartNew();
            BuildContextMenuTweaker();
            if (uiBuild.ElapsedMilliseconds >= 10)
                LogService.Info("performance",
                    $"UI_BUILD_PHASE contextMenuMs={uiBuild.ElapsedMilliseconds} legacyExtras=false totalMs={uiBuild.ElapsedMilliseconds}");
        }
        return false;
    }
}

