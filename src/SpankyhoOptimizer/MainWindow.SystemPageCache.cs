using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private List<UIElement>? _systemPageCache;
    private TweakVirtualRowViewModel[]? _systemVirtualRowsCache;
    private Dictionary<TweakDefinition, TweakVirtualRowViewModel>? _systemVirtualMapCache;
    private StackPanel? _systemVirtualHost;
    private StackPanel? _systemVirtualQueuedHost;
    private int _systemDeferredAtRootBuild;
    private DateTime _systemPageCacheUsedAt;
    // Diagnostics for the cold first-System materialization: how many Low
    // priority dispatcher turns were consumed and when the virtual cards
    // actually became available. Read-only instrumentation, no UI effect.
    private int _systemDeferredDispatchTurns;
    private long _systemDeferredQueuedTimestamp;
    private long _systemDeferredReadyTimestamp;

    private bool TryAttachSystemPageCache(CancellationToken token)
    {
        if (_systemPageCache == null || _systemVirtualRowsCache == null || _systemVirtualMapCache == null)
            return false;

        // A System page is many shallow WinUI roots. Invalidate their common
        // hosts only once, as on Overview and GPU, rather than once per root.
        foreach (var child in _systemPageCache)
            AttachCachedElement(child, deferHostInvalidation: true);
        ContentStack.InvalidateMeasure();
        ContentStack.InvalidateArrange();
        _contentLayerHost?.InvalidateMeasure();
        PageHost?.InvalidateMeasure();

        _virtualTweakRows = _systemVirtualRowsCache;
        _virtualTweakRowMap = _systemVirtualMapCache;

        _systemPageCacheUsedAt = DateTime.UtcNow;
        RefreshVirtualTweakRows();
        if (_systemVirtualHost is { Children.Count: 0 }) ScheduleSystemVirtualCards(token);
        ScheduleDeferredVirtualGroups("system");
        return true;
    }

    private void ScheduleSystemVirtualCards(CancellationToken token)
    {
        var host = _systemVirtualHost;
        if (host == null || host.Children.Count > 0 || ReferenceEquals(_systemVirtualQueuedHost, host)) return;
        _systemVirtualQueuedHost = host;
        int generation = _navigationGeneration;
        if (_systemPageCache == null && _systemDeferredQueuedTimestamp == 0)
        {
            // One cold build may legitimately span two dispatcher turns
            // (resources, then catalog + cards). Keep its original start stamp
            // across that re-queue; only a new cold build starts a new sample.
            _systemDeferredDispatchTurns = 0;
            _systemDeferredReadyTimestamp = 0;
            _systemDeferredQueuedTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        // Normal, not Low: the measured cold-start queue behind the deferred
        // titlebar/sidebar/window-setup work starved this content build for
        // ~115-123 ms (Debug, 3 runs). Normal priority keeps the user-requested
        // System cards at ~30-35 ms queue wait while the remaining shell
        // cosmetics still finish a few ms later. The work itself is unchanged.
        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            ScheduleSystemVirtualCardsTurn(host, generation, token);
        });
        // A shutting-down dispatcher may reject the callback. Never leave
        // the host marked as queued, otherwise later navigation cannot retry.
        if (!queued && ReferenceEquals(_systemVirtualQueuedHost, host))
            _systemVirtualQueuedHost = null;
    }

    private void CaptureSystemPageCache()
    {
        _systemPageCache = SnapshotChildren(ContentStack);
        _systemVirtualRowsCache = _virtualTweakRows;
        _systemVirtualMapCache = new Dictionary<TweakDefinition, TweakVirtualRowViewModel>(_virtualTweakRowMap);
        _systemPageCacheUsedAt = DateTime.UtcNow;
    }

    private void InvalidateSystemPageCache()
    {
        if (ReferenceEquals(_virtualTweakRows, _systemVirtualRowsCache))
            ClearVirtualTweakRows();

        // Invalidation must also release a hidden pinned XAML subtree, or its
        // native visuals would outlive the cache TTL / memory-pressure trim.
        var pinned = _persistentSystemHost;
        _persistentSystemHost = null;
        if (pinned != null && !ReferenceEquals(pinned, ContentStack))
        {
            if (_contentLayerHost.Children.Contains(pinned))
                _contentLayerHost.Children.Remove(pinned);
            pinned.Children.Clear();
        }

        ClearDeferredVirtualGroups("system");
        _systemPageCache = null;
        _systemVirtualRowsCache = null;
        _systemVirtualMapCache = null;
        _systemVirtualHost = null;
        _systemVirtualQueuedHost = null;
        _systemDeferredAtRootBuild = 0;
        _systemPageCacheUsedAt = default;
        // Timing diagnostics belong to the last real cold build. Do not clear
        // them here: an unrelated invalidation (theme resources after first
        // render) may run between scheduling and the deferred callback and
        // must not erase the measurement of the build that is still pending.
    }

    // Count rendered UI groups, rather than catalog VMs or queued work.
    private int CountAttachedSystemGroups()
    {
        if (_systemVirtualHost?.Children.OfType<StackPanel>().FirstOrDefault() is not StackPanel sectionRoot)
            return 0;
        if (sectionRoot.Children.OfType<Grid>().FirstOrDefault(g => Equals(g.Tag, "glass-groups")) is Grid groupGrid &&
            groupGrid.Children.Count >= 2 &&
            groupGrid.Children[0] is Panel left &&
            groupGrid.Children[1] is Panel right)
            return left.Children.Count + right.Children.Count;
        return Math.Max(0, sectionRoot.Children.Count - 1); // dashboard intro
    }

    internal async System.Threading.Tasks.Task RunSystemDeferredRenderSmokeAsync()
    {
        await RunSystemDeferredRenderSmokeAsyncPhase();
    }
}

