using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private List<UIElement>? _fixerStaticCache;
    private List<UIElement>? _fixerPageCache;
    private StackPanel? _fixerAppHealthHost;
    private StackPanel? _fixerStaticActionsHost;
    private StackPanel? _fixerHeroHost;
    private bool _fixerHeroQueued;
    private bool _fixerStaticActionsQueued;
    private DateTime _fixerDynamicAt;

    private bool TryAttachFixerPageCache(CancellationToken token)
    {
        if (_fixerPageCache == null) return false;
        if (_fixerAppHealthHost == null)
        {
            LogService.Info("fixer", "Fixer cached page missing dynamic host; rebuilding page instead of leaving loading placeholder.");
            InvalidateFixerPageCache();
            return false;
        }
        ContentStack.Children.Clear();
        foreach (var child in _fixerPageCache) AttachCachedElement(child);
        // Any queued batch belongs to the previous navigation token.
        // Re-arm work for this visit so rapid section switching cannot strand an empty host.
        _fixerStaticActionsQueued = false;
        _fixerHeroQueued = false;
        ScheduleDeferredFixerHero(token);
        if (_fixerStaticActionsHost != null && _fixerStaticActionsHost.Children.Count < 7)
            ScheduleDeferredFixerStaticActions(token);
        // Cached buttons capture the previous navigation token. Always rebind
        // diagnostics/actions to the current navigation, even within 15 seconds.
        // ScanCachedAsync still reuses its service cache when it is fresh.
        if (_fixerAppHealthHost != null)
        {
            int generation = _navigationGeneration;
            var appHealthHost = _fixerAppHealthHost;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "fixer" ||
                    !ReferenceEquals(_fixerAppHealthHost, appHealthHost) ||
                    !ReferenceEquals(_fixerAppHealthHost, appHealthHost))
                    return;
                LogService.Info("fixer", $"Fixer cached diagnostics refresh accepted: generation={generation}.");
                _fixerDynamicAt = DateTime.UtcNow;
                SafeTaskService.Forget(LoadAppHealthAsync(appHealthHost, token), "fixer", "Cached App Health");
            }))
                LogService.Info("fixer", "Fixer cached refresh UI dispatch rejected.");
        }
        return true;
    }

    private void CaptureFixerPageCache()
    {
        var cache = new List<UIElement>(ContentStack.Children.Count);
        foreach (UIElement child in ContentStack.Children)
            cache.Add(child);
        _fixerPageCache = cache;
        _fixerDynamicAt = DateTime.UtcNow;
    }

    private void InvalidateFixerDynamicCache()
    {
        _fixerDynamicAt = default;
    }

    private void InvalidateFixerPageCache()
    {
        _fixerPageCache = null;
        _fixerStaticCache = null;
        _fixerAppHealthHost = null;
        _fixerStaticActionsHost = null;
        _fixerHeroHost = null;
        _fixerHeroQueued = false;
        _fixerStaticActionsQueued = false;
        _fixerDynamicAt = default;
    }

    private void InvalidateFixerStaticCache() => InvalidateFixerPageCache();


    internal async System.Threading.Tasks.Task RunFixerDeferredHeroSmokeAsync()
    {
        await ShowSectionAsync("fixer");
        var first = _fixerHeroHost;
        if (first == null || _fixerPageCache == null)
            throw new InvalidOperationException("Fixer foreground placeholder or cache missing.");
        for (int i = 0; i < 80 && first.Children.Count == 0; i++)
            await System.Threading.Tasks.Task.Delay(20);
        if (first.Children.Count != 1)
            throw new InvalidOperationException("Fixer deferred hero failed to materialize.");

        await ShowSectionAsync("overview");
        await ShowSectionAsync("fixer");
        if (!ReferenceEquals(first, _fixerHeroHost) || first.Children.Count != 1 ||
            _fixerStaticActionsHost == null)
            throw new InvalidOperationException("Fixer cached hero was lost on navigation.");
        for (int i = 0; i < 80 && _fixerStaticActionsHost.Children.Count < 7; i++)
            await System.Threading.Tasks.Task.Delay(20);
        if (_fixerStaticActionsHost.Children.Count != 7)
            throw new InvalidOperationException("Fixer deferred repair actions were stranded.");

        // A cancelled low-priority batch can leave 1..6 native action cards
        // attached to the cached host. Reproduce that exact partial state,
        // navigate away, then demand completion with no missing/duplicate cards.
        var actionsHost = _fixerStaticActionsHost;
        for (int i = 0; i < 3; i++)
            actionsHost.Children.RemoveAt(actionsHost.Children.Count - 1);
        await ShowSectionAsync("overview");
        await ShowSectionAsync("fixer");
        if (!ReferenceEquals(first, _fixerHeroHost) ||
            !ReferenceEquals(actionsHost, _fixerStaticActionsHost))
            throw new InvalidOperationException("Fixer resumed partial cache lost stable host identity.");
        for (int i = 0; i < 80 && actionsHost.Children.Count < 7; i++)
            await System.Threading.Tasks.Task.Delay(20);
        if (actionsHost.Children.Count != 7)
            throw new InvalidOperationException("Fixer partial static action batch failed to resume.");

        await ShowSectionAsync("overview");
        LogService.Info("performance", "FIXER_HERO_LIFECYCLE_SMOKE_OK hero=1 actions=7 cached=true partialResume=true");
    }


}

