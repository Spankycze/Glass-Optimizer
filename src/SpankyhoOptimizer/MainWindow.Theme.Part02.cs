using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task ApplyStartupThemeResourcesAfterFirstRenderAsync()
    {
        System.Threading.CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            await Task.Delay(850, token).ConfigureAwait(false);

            long idleWaitMs = 0;
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested();
                TimeSpan sinceNavigation = DateTime.UtcNow - _lastNavigationUtc;
                if (sinceNavigation >= TimeSpan.FromMilliseconds(300)) break;
                int delay = Math.Clamp(320 - (int)sinceNavigation.TotalMilliseconds, 50, 320);
                await Task.Delay(delay, token).ConfigureAwait(false);
                idleWaitMs += delay;
            }

            if (!await RunStartupThemeResourceStageAsync("toggle-on", ApplyToggleOnThemeResources, token).ConfigureAwait(false)) return;
            if (!await RunStartupThemeResourceStageAsync("toggle-off", ApplyToggleOffThemeResources, token).ConfigureAwait(false)) return;
            if (!await RunStartupThemeResourceStageAsync("selection", ApplySelectionThemeResources, token).ConfigureAwait(false)) return;
            if (!await RunStartupThemeResourceStageAsync("accent", ApplyAccentThemeResources, token).ConfigureAwait(false)) return;
            LogService.Info("performance", $"THEME_STARTUP_RESOURCES_DEFERRED_OK stages=4 idleWaitMs={idleWaitMs}");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Normal window shutdown.
        }
    }

    private Task<bool> RunStartupThemeResourceStageAsync(string stage, Action<ResourceDictionary> apply, System.Threading.CancellationToken token)
    {
        if (token.IsCancellationRequested)
            return Task.FromResult(false);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested)
            {
                tcs.TrySetResult(false);
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                if (Application.Current?.Resources is ResourceDictionary resources)
                    apply(resources);
                tcs.TrySetResult(true);
            }
            catch (Exception ex)
            {
                LogService.Error("theme", $"Startup theme resource stage failed: {stage}", ex);
                tcs.TrySetException(ex);
            }
        }))
            tcs.TrySetResult(false);
        return tcs.Task;
    }

    private static Brush SectionCardBackgroundBrush()
        => UseGlassChrome ? GlassSurfaceBrush() : UseNeutralSectionChrome ? NeutralCardSurface() : (_darkTheme ? (_sectionDarkCardBackground ??= OverviewCardBackgroundBrush()) : SurfaceElevatedBrush());

    private static Brush SectionBorderBrush()
        => UseGlassChrome ? GlassBorderBrush() : UseNeutralSectionChrome ? NeutralCardEdge() : (_darkTheme ? (_sectionDarkBorder ??= OverviewNeonBorderBrush()) : BorderThemeBrush());

    private static Brush SectionHeaderBackgroundBrush()
    {
        if (UseGlassChrome) return GlassSurfaceLowBrush();
        if (UseNeutralSectionChrome) return GlassSurfaceLowBrush();
        if (!_darkTheme) return SurfaceElevatedBrush();
        if (_sectionDarkHeaderBackground != null) return _sectionDarkHeaderBackground;

        _sectionDarkHeaderBackground = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 0),
            GradientStops =
            {
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.SectionHeaderStart.R, _themePalette.SectionHeaderStart.G, _themePalette.SectionHeaderStart.B), Offset = 0 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.SectionHeaderMid.R, _themePalette.SectionHeaderMid.G, _themePalette.SectionHeaderMid.B), Offset = .72 },
                new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.SectionHeaderEnd.R, _themePalette.SectionHeaderEnd.G, _themePalette.SectionHeaderEnd.B), Offset = 1 }
            }
        };
        return _sectionDarkHeaderBackground;
    }

    internal async Task RunThemeRenderSmokeAsync()
    {
        var original = _themePreference;
        string? originalSub = _sub;
        await RunThemeRenderSmokeAsyncPhase(original, originalSub);
    }

    private async Task ChangeThemeAsync(AppThemePreference preference)
    {
        InvalidateOverviewPageCache(forceRelease: true);
        InvalidateSettingsPageCache();
        InvalidateThemesPageCache();
        InvalidateContextMenuUiCache();
        InvalidateAiPageCache();
        InvalidateDebloatPageCache();
        InvalidateGpuPageCache(includeStaticShell: true);
        InvalidateNetworkPageCache();
        InvalidateStoragePageCache(includeStaticShell: true);
        InvalidateMemoryRecommendedPanel();
        InvalidateDefenderPageCache(includeStaticShell: true);
        InvalidatePowerPageCache();
        InvalidateRestorePageCache();
        InvalidateComponentsPageCache();
        InvalidateStartupPageCache();
        InvalidateUpdatePageCache();
        InvalidateSpicetifyPageCache();
        InvalidateSystemPageCache();
        InvalidatePrivacyPageCache();
        InvalidateUiPageCache();
        InvalidateFixerStaticCache();
        _themePreference = preference;
        _darkTheme = AppThemeService.ResolveDark(preference);
        NativeTitleBarService.ApplyClassBackground(_windowHandle, _darkTheme);
        _themePalette = AppThemeEngine.Resolve(preference, _darkTheme);
        ResetThemeBrushCaches();
        ApplyThemeResources();
        // Palette transitions are kept for internal visual regression only.
        // The production UI uses fixed Dark Glass; never persist test palettes
        // or rewrite the user's old theme setting during a QA run.
        string current = _section;
        _subSelectorCache.Clear();

        // BuildShell creates a brand-new titlebar tree. Never carry primed/content references
        // from the previous theme into the replacement shell.
        _customTitleBarPrimed = false;
        System.Threading.Volatile.Write(ref _startupTitlebarThemeCompleted, false);
        _titleBarLogoImage = null;

        RunWithOverviewPalette(() =>
        {
            BuildShell();
            CompleteDeferredMainTabs();
            ActivateCustomTitleBarNow();
            // Finish the replacement header before navigation restores the section palette.
            CompleteDeferredTitleBarVisuals();
        });
        UpdateDirtyState();
        try { ApplyWindowTitleBarTheme(); }
        catch (System.Exception ex) { LogService.Error("theme", "Titlebar refresh after theme change", ex); }
        await ShowSectionAsync(current);
    }
}