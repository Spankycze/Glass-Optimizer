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

    internal async System.Threading.Tasks.Task RunSystemDeferredRenderSmokeAsyncPhase()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("system");
        long foregroundMs = sw.ElapsedMilliseconds;
        if (foregroundMs > 35)
            throw new InvalidOperationException($"System render-first foreground too slow: {foregroundMs} ms.");

        for (int i = 0; i < 80 && _systemPageCache == null; i++)
            await System.Threading.Tasks.Task.Delay(25);
        var expectedIds = CatalogService.GetTweaks("system").Select(t => t.Id)
            .Concat(CatalogService.GetGlassSystemSupplementTweaks().Select(t => t.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actualIds = _systemVirtualRowsCache?.Select(row => row.Source?.Id ?? "").ToArray();
        if (_systemPageCache == null || actualIds == null || actualIds.Length != expectedIds.Count ||
            !expectedIds.SetEquals(actualIds))
            throw new InvalidOperationException($"System deferred render cache coverage mismatch: expected={expectedIds.Count} actual={actualIds?.Length ?? 0}.");
        int expectedGroups = _darkTheme
            ? _tweaks.Select(GlassSystemGroup).Distinct(StringComparer.OrdinalIgnoreCase).Count()
            : _tweaks.Select(x => x.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        int immediatelyRendered = ImmediateVirtualGroupCount("system");
        if (_systemDeferredAtRootBuild != expectedGroups - immediatelyRendered)
            throw new InvalidOperationException(
                $"System first-paint coverage mismatch: groups={expectedGroups} immediate={immediatelyRendered} queued={_systemDeferredAtRootBuild}.");
        int initialAttachedGroups = CountAttachedSystemGroups();
        if (initialAttachedGroups < immediatelyRendered)
            throw new InvalidOperationException(
                $"System first page root is too sparse: expected at least {immediatelyRendered}, found {initialAttachedGroups} groups.");

        for (int i = 0; i < 80 && GetDeferredVirtualGroupCount("system") > 0; i++)
            await System.Threading.Tasks.Task.Delay(25);
        int remaining = GetDeferredVirtualGroupCount("system");
        if (remaining != 0)
            throw new InvalidOperationException($"System deferred virtual groups incomplete: {remaining} remaining.");
        // Models alone do not prove the user can see the settings: verify the
        // attached UI groups once the deferred queue has fully drained.
        int visibleGroups = CountAttachedSystemGroups();
        if (visibleGroups != expectedGroups)
            throw new InvalidOperationException(
                $"System displayed groups mismatch: expected={expectedGroups} actual={visibleGroups}.");
        LogService.Info("performance", $"SYSTEM_GROUP_COVERAGE_SMOKE_OK tweaks={actualIds.Length} groups={visibleGroups} pending={remaining}");
        if (_systemPageCache.Count != 1)
            throw new InvalidOperationException($"System single-root cache mismatch: {_systemPageCache.Count} roots.");

        int capturedDeferredGroups = _systemDeferredAtRootBuild;
        var cachedRoot = _systemPageCache[0];
        var originalHost = ContentStack;
        await ShowSectionAsync("settings");
        if (!ReferenceEquals(_persistentSystemHost, originalHost) ||
            originalHost.Visibility != Visibility.Collapsed ||
            !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cachedRoot), originalHost))
            throw new InvalidOperationException("System cached tree was detached instead of parked.");
        await ShowSectionAsync("system");
        if (!ReferenceEquals(ContentStack, originalHost) ||
            originalHost.Visibility != Visibility.Visible ||
            !ReferenceEquals(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(cachedRoot), originalHost))
            throw new InvalidOperationException("System cached tree was not restored in its original host.");
        await ShowSectionAsync("settings");
        InvalidateSystemPageCache();
        if (_persistentSystemHost != null || _contentLayerHost.Children.Contains(originalHost))
            throw new InvalidOperationException("Expired pinned System tree remained in the XAML visual layer.");

        LogService.Info("performance",
            $"SYSTEM_DEFERRED_SMOKE_OK foregroundMs={foregroundMs} deferredAtRoot={capturedDeferredGroups} singleRoot=1 pinnedHost=PASS deferredTurns={_systemDeferredDispatchTurns}");
    }
}

