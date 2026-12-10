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
        if (key == "system" && TryAttachSystemPageCache(token))
        {
            bool systemStale = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var systemDetectedAt) ||
                DateTime.UtcNow - systemDetectedAt > TimeSpan.FromSeconds(90);
            if (systemStale)
                ScheduleRenderFirstBackground("system", tweakCacheKey, _tweaks.ToArray(), true, token);
            return true;
        }
        if (key == "privacy" && TryAttachPrivacyPageCache())
        {
            bool privacyStale = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var privacyDetectedAt) ||
                DateTime.UtcNow - privacyDetectedAt > TimeSpan.FromSeconds(90);
            if (privacyStale)
                ScheduleRenderFirstBackground("privacy", tweakCacheKey, _tweaks.ToArray(), true, token);
            return true;
        }
        if (key == "privacy") BuildPrivacyActions();
        if (key == "ui" && TryAttachUiPageCache())
        {
            bool uiStale = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var uiDetectedAt) ||
                DateTime.UtcNow - uiDetectedAt > TimeSpan.FromSeconds(90);
            if (uiStale)
                ScheduleRenderFirstBackground("ui", tweakCacheKey, _tweaks.ToArray(), true, token);
            return true;
        }
        if (key == "memory")
        {
            BuildMemoryActions();
        }
        if (key == "storage")
        {
            long storagePreMs = navPhase.ElapsedMilliseconds;
            var storageForeground = Stopwatch.StartNew();
            bool storageStale = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var storageDetectedAt) || DateTime.UtcNow - storageDetectedAt > TimeSpan.FromSeconds(90);
            if (TryAttachStoragePageCache(token))
            {
                // Refresh expired tweak states without discarding a healthy
                // storage UI. The cache attach already refreshes stale disk
                // health/advanced panels and resumes deferred content.
                if (storageStale)
                    SafeTaskService.Forget(
                        RunStorageDeferredStateAfterSettleAsync(tweakCacheKey, _tweaks.ToArray(), true, token, generation),
                        "storage", "Refresh stale storage tweaks without rebuilding page");
                return true;
            }
            if (storageStale) InvalidateStoragePageCache();

            AttachStorageStaticShell(token, out long storageHeroMs, out long storageMetricsMs);

            BuildStorageActions(token);
            ScheduleStorageOptimizationAdvisor(token);
            long storageActionsMs = storageForeground.ElapsedMilliseconds - storageHeroMs - storageMetricsMs;
            ScheduleStorageTools(token);
            long storageScheduleMs = storageForeground.ElapsedMilliseconds - storageHeroMs - storageMetricsMs - storageActionsMs;
            // Repeated cached navigation commonly takes 0ms. Retain actionable
            // slow-path diagnostics without flooding performance-smoke output.
            if (storageForeground.ElapsedMilliseconds >= 5)
                LogService.Info("performance",
                    $"STORAGE_FOREGROUND_PHASE preStorageMs={storagePreMs} catalogMs={storageCatalogMs} heroMs={storageHeroMs} metricsMs={storageMetricsMs} actionsMs={storageActionsMs} scheduleMs={storageScheduleMs} totalMs={storageForeground.ElapsedMilliseconds}");
        }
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

