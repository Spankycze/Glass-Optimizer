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

    private (bool Handled, Stopwatch NavPhase) ShowSectionShellPhase(string key, int generation, CancellationToken token)
    {
        var navPhase = Stopwatch.StartNew();
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration) throw new OperationCanceledException(token);
        string previousSection = _section;
        CleanupForNavigation(key);
        long cleanupMs = navPhase.ElapsedMilliseconds;
        _section = key;
        if (key == "overview" && _windowTelemetryActive)
            SignalLiveMetricsWake();
        _themeSection = key;
        UpdateGlassShell();
        bool overviewNoScroll = string.Equals(key, "overview", StringComparison.OrdinalIgnoreCase) &&
            (RootGrid.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth) >= 1200 &&
            (RootGrid.ActualHeight > 1 ? RootGrid.ActualHeight : 860) >= 790;
        if (!overviewNoScroll && _pageScroll.VerticalScrollMode != ScrollMode.Enabled)
            _pageScroll.VerticalScrollMode = ScrollMode.Enabled;
        if (overviewNoScroll)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (generation != _navigationGeneration || _section != "overview") return;
                if (Math.Abs(_pageScroll.VerticalOffset) > 0.1)
                    _pageScroll.ChangeView(null, 0, null, true);
                if (_pageScroll.VerticalScrollMode != ScrollMode.Disabled)
                    _pageScroll.VerticalScrollMode = ScrollMode.Disabled;
            });
        }
        if (ActionBar.Visibility != Visibility.Collapsed)
            ActionBar.Visibility = Visibility.Collapsed;
        _powerPageCacheAttached = false;
        long stateMs = navPhase.ElapsedMilliseconds;
        ClearNavigationHostsFast(previousSection, key);
        long clearMs = navPhase.ElapsedMilliseconds;
        SectionDefinition sectionDefinition = key == "overview"
            ? StartupOverviewSection
            : key == "system"
                ? StartupSystemSection
            : key == "components"
                ? new SectionDefinition(
                    "components",
                    _sub ?? "Služby",
                    _sub switch
                    {
                        "Ovladače" => "Správa ovladačů a kompatibility zařízení",
                        "Task Scheduler" => "Plánované úlohy a doporučené nastavení",
                        _ => "Bezpečné doporučené nastavení služeb"
                    },
                    "\uE713")
                : CatalogService.GetSection(key);
        long catalogMs = navPhase.ElapsedMilliseconds;
        UpdateVisualSelection(key, sectionDefinition.IconGlyph);
        long selectionMs = navPhase.ElapsedMilliseconds;
        Visibility targetHeroVisibility = key == "overview" ? Visibility.Visible : Visibility.Collapsed;
        if (ShowSectionShellTailPhase(key, navPhase, cleanupMs, stateMs, clearMs, catalogMs, selectionMs, sectionDefinition, targetHeroVisibility))
            return (true, navPhase);
        return (false, navPhase);
    }

    private async Task<(bool Handled, string TweakCacheKey, Stopwatch? SystemForeground, long SystemCatalogMs, bool DeferSystemCatalog)> ShowSectionCatalogPhaseAsync(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        BuildSubSelector(key, token, generation, navPhase);

        if (await BuildSectionPageAsync(key, token, generation, navPhase)) return (true, "", null, 0, false);

        Stopwatch? systemForeground = key == "system" ? Stopwatch.StartNew() : null;
        Stopwatch? storageCatalogPhase = key == "storage" ? Stopwatch.StartNew() : null;
        string tweakCacheKey = key + "|" + (_sub ?? "");
        // First System navigation needs only the empty virtual host. Construct
        // catalog definitions in the existing LOW-priority root callback after
        // foreground has returned, not synchronously on WinUI and not in a
        // racing worker whose scheduling can delay the 35ms first-paint gate.
        bool deferSystemCatalog = key == "system" && _systemPageCache == null &&
            !_tweakCache.ContainsKey("system|");
        if (deferSystemCatalog)
        {
            _tweaks = EmptyComponentTweaks;
        }
        else
        {
            if (!_tweakCache.TryGetValue(tweakCacheKey, out var cachedTweaks))
            {
                cachedTweaks = CatalogService.GetTweaks(key, _sub);
                _tweakCache[tweakCacheKey] = cachedTweaks;
            }
            _tweaks = key == "system" ? GlassSystemTweaks(cachedTweaks) : cachedTweaks;
        }
        long systemCatalogMs = systemForeground?.ElapsedMilliseconds ?? 0;
        long storageCatalogMs = storageCatalogPhase?.ElapsedMilliseconds ?? 0;
        if (await AttachSectionPageCacheAsync(key, token, generation, navPhase, storageCatalogMs, tweakCacheKey)) return (true, tweakCacheKey, systemForeground, systemCatalogMs, deferSystemCatalog);
        return (false, tweakCacheKey, systemForeground, systemCatalogMs, deferSystemCatalog);
    }

    private async Task ShowSectionRenderPhaseAsync(string key, CancellationToken token, int generation, Stopwatch navPhase, string tweakCacheKey, Stopwatch? systemForeground, long systemCatalogMs, bool deferSystemCatalog)
    {
        var renderTailPerf = Stopwatch.StartNew();
        bool renderFirst = key is "system" or "privacy" or "network" or "memory" or "ui" or "storage" or "update";
        // All render-first sections defer tweak detection and its immediate/lazy
        // partition to the low-priority dispatcher. Avoid two useless LINQ
        // enumerations + arrays on the cold foreground navigation hot path.
        TweakDefinition[] lazyTweaks = renderFirst ? Array.Empty<TweakDefinition>() : _tweaks.Where(x => x.LazyDetect).ToArray();
        TweakDefinition[] immediateTweaks = renderFirst ? Array.Empty<TweakDefinition>() : _tweaks.Where(x => !x.LazyDetect).ToArray();
        long splitTweaksMs = renderTailPerf.ElapsedMilliseconds;
        bool staleDetection = !_tweakCacheTime.TryGetValue(tweakCacheKey, out var detectedAt) || DateTime.UtcNow - detectedAt > TimeSpan.FromSeconds(90);
        await ShowSectionRenderPhaseAsyncPhase(key, token, generation, tweakCacheKey, systemForeground, systemCatalogMs, deferSystemCatalog, renderTailPerf, renderFirst, lazyTweaks, immediateTweaks, splitTweaksMs, staleDetection);
    }
}
