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
    private List<UIElement>? _storagePageCache;
    private Border? _storageStaticHero;
    private Grid? _storageStaticMetrics;
    private StackPanel? _storageStaticShellHost;
    private int _storageStaticShellQueuedGeneration;
    private StackPanel? _storageSnapshotShellHost;
    private int _storageSnapshotShellQueuedGeneration;
    private StackPanel? _storageSnapshotBody;
    private bool _storageSnapshotReady;
    private int _storageSnapshotLoadGeneration;
    private StackPanel? _storageTweakHost;
    private int _storageTweakQueuedGeneration;
    private int _storageTweakNextIndex;
    private StackPanel? _storageHealthBody;
    private StackPanel? _storageAdvancedBody;
    private DateTime _storagePanelRefreshAt;
    private DateTime _storagePageCacheUsedAt;
    private long _storagePageRevisionStamp;
    private long _storageLastCacheAttachMs;

    private void EnsureStorageStaticShell()
    {
        _storageStaticHero ??= BuildModernSectionHero(
            "storage",
            "Storage",
            "NVMe / SSD stav, TRIM, driver mode a údržba bez zbytečných low-level voleb.",
            "NVMe / SSD",
            "Driver • TRIM • cache • cleanup");

        _storageStaticMetrics ??= BuildDashboardMetricGrid(
            BuildDashboardMetric("TRIM", "Read-back", "Skutečný stav v Storage kartě"),
            BuildDashboardMetric("NVMe", "Driver", "Microsoft / vendor režim"),
            BuildDashboardMetric("Cleanup", "Údržba", "Bez shader cache"),
            BuildDashboardMetric("Tweaky", "Rozbalené", "Ruční volby níže"));
    }

    private void AttachStorageStaticShell(CancellationToken token, out long heroMs, out long metricsMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        if (_storageStaticHero != null && _storageStaticMetrics != null)
        {
            // Reattaching the built host keeps the 10px static spacing. Until the visual tree is
            // realised neither VisualTreeHelper nor Parent reports it as the elements' owner, so
            // AttachCachedElement cannot release it and moving the children one by one throws
            // 0x800F1000 on the next Add.
            if (_storageStaticShellHost is { Children.Count: 2 } builtShell)
            {
                AttachCachedElement(builtShell);
                heroMs = sw.ElapsedMilliseconds;
                metricsMs = 0;
                return;
            }

            // A shell dropped without cleanup still owns the cached pair; release it there first.
            if (_storageStaticShellHost != null)
            {
                _storageStaticShellHost.Children.Remove(_storageStaticHero);
                _storageStaticShellHost.Children.Remove(_storageStaticMetrics);
            }
            _storageStaticShellHost = null;
            _storageStaticShellQueuedGeneration = 0;

            AttachCachedElement(_storageStaticHero);
            heroMs = sw.ElapsedMilliseconds;
            AttachCachedElement(_storageStaticMetrics);
            metricsMs = sw.ElapsedMilliseconds - heroMs;
            return;
        }

        _storageStaticShellHost = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        ContentStack.Children.Add(_storageStaticShellHost);
        ScheduleStorageStaticShell(_storageStaticShellHost, token);

        heroMs = sw.ElapsedMilliseconds;
        metricsMs = 0;
    }

    private void ScheduleStorageStaticShell(StackPanel host, CancellationToken token)
    {
        int generation = _navigationGeneration;
        if (_storageStaticShellQueuedGeneration == generation || host.Children.Count > 0)
            return;

        _storageStaticShellQueuedGeneration = generation;
        void ReleaseQueueTicket()
        {
            if (_storageStaticShellQueuedGeneration == generation)
                _storageStaticShellQueuedGeneration = 0;
        }
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            ReleaseQueueTicket();
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !ReferenceEquals(_storageStaticShellHost, host) ||
                host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            EnsureStorageStaticShell();
            long buildMs = sw.ElapsedMilliseconds;
            AddElementToSubHost(host, _storageStaticHero!);
            long heroMs = sw.ElapsedMilliseconds - buildMs;
            AddElementToSubHost(host, _storageStaticMetrics!);
            long metricsMs = sw.ElapsedMilliseconds - buildMs - heroMs;
            SchedulePageScrollPolicyRefresh();
        }))
            ReleaseQueueTicket();
    }
    private void InvalidateStorageStaticShellCache()
    {
        _storageStaticHero = null;
        _storageStaticMetrics = null;
        _storageStaticShellHost = null;
        _storageStaticShellQueuedGeneration = 0;
    }

    private bool TryAttachStoragePageCache(CancellationToken token)
    {
        if (_storagePageCache == null) return false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var element in _storagePageCache) AttachCachedElement(element);
        long attachMs = sw.ElapsedMilliseconds;

        if (_storageStaticShellHost is { Children.Count: 0 } staticHost) ScheduleStorageStaticShell(staticHost, token);
        if (_storageSnapshotShellHost != null) ScheduleStorageSnapshotShell(token);
        if (_storageActionsHost is { Children.Count: 0 } actionsHost) ScheduleStorageActions(actionsHost, token);
        if (_storageTweakHost != null) ScheduleStorageTweakCards(token);
        ScheduleStorageOptimizationAdvisor(token);
        ScheduleStorageTools(token);
        long scheduleMs = sw.ElapsedMilliseconds - attachMs;

        long refreshStart = sw.ElapsedMilliseconds;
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

    private void ScheduleStorageTweakCards(CancellationToken token)
    {
        int generation = _navigationGeneration;
        if (_storageTweakQueuedGeneration == generation || _storageTweakHost == null) return;

        var host = _storageTweakHost;
        var rows = _tweaks
            .GroupBy(t => t.Group)
            .SelectMany(group => group.Select((tweak, index) => new
            {
                Group = group.Key,
                GroupCount = group.Count(),
                Tweak = tweak,
                FirstInGroup = index == 0
            }))
            .ToArray();
        if (_storageTweakNextIndex >= rows.Length) return;

        _storageTweakQueuedGeneration = generation;
        double totalMs = 0;
        int slices = 0;
        void ReleaseQueueTicket()
        {
            if (_storageTweakQueuedGeneration == generation)
                _storageTweakQueuedGeneration = 0;
        }
        void QueueNext(int index)
        {
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "storage" || !ReferenceEquals(_storageTweakHost, host))
                {
                    ReleaseQueueTicket();
                    return;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                int next = index;
                // Bound both duration and card count. Keep two rows per pass so
                // a cancelled/superseded partial batch can resume safely.
                do
                {
                    var row = rows[next++];
                    if (row.FirstInGroup)
                        host.Children.Add(CreateClassicTweakGroupHeader(row.Group, row.GroupCount));
                    host.Children.Add(CreateClassicTweakCard(row.Tweak));
                }
                while (next < rows.Length && next - index < 2 && sw.Elapsed.TotalMilliseconds < 3);

                _storageTweakNextIndex = next;
                slices++;
                totalMs += sw.Elapsed.TotalMilliseconds;
                if (next < rows.Length)
                    QueueNext(next);
                else
                {
                    ReleaseQueueTicket();
                    SchedulePageScrollPolicyRefresh();
                    LogService.Info("performance",
                        $"STORAGE_TWEAKS_DEFERRED totalMs={totalMs:F2} slices={slices} maxPerTick=2 count={rows.Length}");
                }
            }))
                ReleaseQueueTicket();
        }
        QueueNext(_storageTweakNextIndex);
    }
    private void CaptureStoragePageCache()
    {
        _storagePageCache ??= SnapshotChildren(ContentStack);
        _storagePanelRefreshAt = DateTime.UtcNow;
        _storagePageCacheUsedAt = DateTime.UtcNow;
        _storagePageRevisionStamp = CurrentTweakRevisionStamp();
    }

    private void InvalidateStoragePageCache(bool includeStaticShell = false)
    {
        _storagePageCache = null;

        // A detached StackPanel can keep logical ownership of its children even when
        // VisualTreeHelper reports no parent. Detach reusable static elements before
        // dropping the host reference, otherwise a later reattach can throw 0x800F1000.
        if (_storageStaticShellHost != null)
        {
            if (_storageStaticHero != null && _storageStaticShellHost.Children.Contains(_storageStaticHero))
                _storageStaticShellHost.Children.Remove(_storageStaticHero);
            if (_storageStaticMetrics != null && _storageStaticShellHost.Children.Contains(_storageStaticMetrics))
                _storageStaticShellHost.Children.Remove(_storageStaticMetrics);
        }

        if (includeStaticShell) InvalidateStorageStaticShellCache();
        _storageStaticShellHost = null;
        _storageStaticShellQueuedGeneration = 0;
        _storageSnapshotShellHost = null;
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

