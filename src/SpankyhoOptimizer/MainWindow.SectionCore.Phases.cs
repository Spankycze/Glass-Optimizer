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
        if (_heroDeferredCompleted && HeroTextPanel.Visibility != targetHeroVisibility)
            HeroTextPanel.Visibility = targetHeroVisibility;
        long heroMs = navPhase.ElapsedMilliseconds;
        double targetHeaderHeight = CalculateSectionHeroHeight(
            key,
            RootGrid.ActualWidth > 1 ? RootGrid.ActualWidth : StartupClientWidth);
        // The navigation selection changed SubNav visibility. Apply the final layout once,
        // including the target hero height; the previous flow could do two full passes.
        UpdateRowlessShellGeometry(heroHeightOverride: targetHeaderHeight);
        long headerSizeMs = navPhase.ElapsedMilliseconds;
        string heroTitle = key == "overview" ? "P\u0159ehled" : sectionDefinition.Title;
        string heroSubtitle = key == "overview"
            ? "Hardware, \u017eiv\u00e9 vyu\u017eit\u00ed a stav syst\u00e9mu"
            : sectionDefinition.Subtitle;
        if (_heroDeferredCompleted)
        {
            if (!string.Equals(PageTitle.Text, heroTitle, StringComparison.Ordinal))
                PageTitle.Text = heroTitle;
            if (!string.Equals(PageSubtitle.Text, heroSubtitle, StringComparison.Ordinal))
                PageSubtitle.Text = heroSubtitle;
        }
        long shellMs = navPhase.ElapsedMilliseconds;
        long shellOnlyMs = shellMs - cleanupMs;
        // Keep detailed shell telemetry for genuinely slow navigation only.
        // System used to log every navigation (including 0 ms hot-path soaks), creating
        // avoidable queue/string/disk pressure exactly while measuring navigation.
        if (cleanupMs >= 15 || shellOnlyMs >= 15)
        {
            LogService.Info("performance", $"NAV_PHASE section={key} cleanupMs={cleanupMs} shellMs={shellOnlyMs}");
            LogService.Info("performance",
                $"NAV_SHELL_PHASE section={key} stateMs={stateMs - cleanupMs} clearMs={clearMs - stateMs} catalogMs={catalogMs - clearMs} selectionMs={selectionMs - catalogMs} heroMs={heroMs - selectionMs} headerSizeMs={headerSizeMs - heroMs} textMs={shellMs - headerSizeMs}");
        }
        if (CrashLoopGuardService.SafeMode && !IsSafeModeAllowedSection(key))
        {
            BuildCrashSafeModePage();
            return (true, navPhase);
        }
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
        if (renderFirst)
        {
            var phase = Stopwatch.StartNew();
            if (key == "network")
            {
                _networkTweakHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
                ContentStack.Children.Add(_networkTweakHost);
                ScheduleNetworkTweakCards(token);
            }
            else if (key == "storage")
            {
                _storageTweakHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
                ContentStack.Children.Add(_storageTweakHost);
                ScheduleStorageTweakCards(token);
            }
            else if (key == "system")
            {
                // Only an empty host exists before the first deferred System
                // render. Attach it in that same Low-priority callback so a
                // cold native visual-tree insertion cannot block foreground
                // navigation during a rapid multi-section smoke/user tour.
                _systemVirtualHost = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
                ScheduleSystemVirtualCards(token);
            }
            else
            {
                BuildTweakCards();
            }
            long cardsMs = phase.ElapsedMilliseconds;
            if (key == "system" && systemForeground != null && systemForeground.ElapsedMilliseconds >= 12)
                LogService.Info("performance", $"SYSTEM_FOREGROUND_PHASE catalogMs={systemCatalogMs} preRenderMs={systemForeground.ElapsedMilliseconds - systemCatalogMs - cardsMs} cardsMs={cardsMs} totalMs={systemForeground.ElapsedMilliseconds}");
            if (key == "network") CaptureNetworkPageCache();
            if (key == "update") CaptureUpdatePageCache();
            if (key == "system" && _systemVirtualRowsCache != null) CaptureSystemPageCache();
            if (key == "privacy") CapturePrivacyPageCache();
            if (key == "ui") CaptureUiPageCache();
            // Zero-ms navigation must not queue two performance.log writes.
            // Slow paths still retain both diagnostics for investigation.
            long tailMs = renderTailPerf.ElapsedMilliseconds;
            if (cardsMs >= 5 || tailMs >= 12)
            {
                if (key is "network" or "storage" or "gpu")
                    LogService.Info("performance", $"RENDER_TAIL_PHASE section={key} splitMs={splitTweaksMs} cardsMs={cardsMs} totalMs={tailMs}");
                LogService.Info("performance", $"TWEAK_UI_PHASE section={key} count={_tweaks.Count} cardsMs={cardsMs}");
            }
            if (key == "storage")
            {
                int storageDeferredGeneration = generation;
                TweakDefinition[] storageDeferredTweaks = _tweaks.ToArray();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (token.IsCancellationRequested || storageDeferredGeneration != _navigationGeneration || _section != "storage") return;
                    SafeTaskService.Forget(RunStorageDeferredStateAfterSettleAsync(tweakCacheKey, storageDeferredTweaks, staleDetection, token, storageDeferredGeneration), "storage", "Deferred storage state");
                });
            }
            else if (!deferSystemCatalog)
            {
                // A deferred first-System catalog schedules its own state
                // detection after the root has its real 57 model definitions.
                ScheduleRenderFirstBackground(key, tweakCacheKey, _tweaks.ToArray(), staleDetection, token);
            }
            return;
        }
        if (staleDetection)
        {
            await _engine.DetectAsync(immediateTweaks, token);
            ThrowIfNavigationStale(generation, token);
            _tweakCacheTime[tweakCacheKey] = DateTime.UtcNow;
        }
        await BuildHardwareRecommendedPanelAsync(key, _tweaks, token);
        ThrowIfNavigationStale(generation, token);
        BuildTweakCards();
        if (lazyTweaks.Length > 0) SafeTaskService.Forget(DetectLazyTweaksAsync(key, lazyTweaks, token), "tweaks", "Lazy detect " + key);
    }
}

