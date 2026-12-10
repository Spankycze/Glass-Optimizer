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
        try
        {
            // This checks an actual eight-second inactive-cache deadline.
            // Record it separately so release profiling never attributes the
            // intentional memory-lifetime wait to slow theme switching.
            var cacheLifetimeSmokeSw = System.Diagnostics.Stopwatch.StartNew();
            await RunThemesPageCacheSmokeAsync();
            LogService.Info("release-ui-smoke", $"THEMES_CACHE_LIFETIME_SMOKE_OK ms={cacheLifetimeSmokeSw.ElapsedMilliseconds} ttlMs={ThemesPageCacheTtl.TotalMilliseconds:0}");
            var themeVariantSmokeSw = System.Diagnostics.Stopwatch.StartNew();
            AppThemePreference[] themes =
            {
                AppThemePreference.Dark,
                AppThemePreference.SolidDark
            };

            foreach (var theme in themes)
            {
                await ChangeThemeAsync(theme);
                if (theme == AppThemePreference.SolidDark)
                {
                    if (_startupTitlebarNativeApplied || UseGlassChrome ||
                        !UseDarkAcrylicBackdrop || !MainWindow.IsSolidDarkTheme ||
                        AppTitleBar.Visibility != Visibility.Visible ||
                        AppTitleBar.Children.Count == 0 || _titleBarLogoImage == null ||
                        SolidDarkTintOpacity <= GlassTintOpacity ||
                        SolidDarkLuminosityOpacity <= GlassLuminosityOpacity ||
                        SurfaceAltBrush().Color.A <= 12 || SurfaceAltBrush().Color.A >= 255)
                        throw new InvalidOperationException("SolidDark theme did not preserve its translucent custom titlebar or weaker Glass backdrop.");
                }
                else
                {
                    if (_startupTitlebarNativeApplied)
                        throw new InvalidOperationException($"{theme} theme unexpectedly restored the opaque native DWM titlebar path.");
                    if (!_customTitleBarPrimed || AppTitleBar.Visibility != Visibility.Visible ||
                        AppTitleBar.Children.Count == 0 || _titleBarLogoImage == null)
                        throw new InvalidOperationException($"{theme} theme did not restore the custom transparent titlebar shell.");
                }

                // Reselecting an already active user palette is a no-op, not a
                // second expensive BuildShell/cache invalidation. Check the
                // exact titlebar child reference to catch accidental rebuilds.
                int titlebarChildCountBeforeReselect = AppTitleBar.Children.Count;
                var titlebarBeforeReselect = titlebarChildCountBeforeReselect > 0 ? AppTitleBar.Children[0] : null;
                int generationBeforeReselect = _navigationGeneration;
                await SelectThemePreviewAsync(theme);
                bool titlebarReferenceStable = titlebarBeforeReselect == null ||
                    (AppTitleBar.Children.Count > 0 && ReferenceEquals(AppTitleBar.Children[0], titlebarBeforeReselect));
                if (_themePreference != theme ||
                    _navigationGeneration != generationBeforeReselect ||
                    AppTitleBar.Children.Count == 0 || !titlebarReferenceStable)
                    throw new InvalidOperationException($"{theme} active theme selection rebuilt the shell or navigated. preference={_themePreference} expected={theme} generation={_navigationGeneration} before={generationBeforeReselect} visibility={AppTitleBar.Visibility} children={AppTitleBar.Children.Count} beforeChildren={titlebarChildCountBeforeReselect} referenceStable={titlebarReferenceStable}.");
                LogService.Info("release-ui-smoke", $"THEME_PREVIEW_RESELECT_NOOP_OK theme={theme}");

                // Native shape can be checked only after the replacement tree is connected/measured.
                for (int frame = 0; frame < 40 && (RootGrid.XamlRoot == null || RootGrid.ActualWidth < 50); frame++)
                    await Task.Delay(25);
                if (theme != AppThemePreference.SolidDark)
                    VerifyGlassBackdropLifecycle();
                ValidateNeutralUiRegressionSmoke();
                await ShowSectionAsync("overview");
                await ShowSectionAsync("settings");
                await ShowSectionAsync("network");
                await ShowSectionAsync("storage");
                await ShowSectionAsync("startup");
                await ShowSectionAsync("gpu");
                LogService.Info("theme", $"THEME_VARIANT_SMOKE_OK theme={theme} dark={_darkTheme}");
            }

            await ShowSectionAsync("update");
            await ShowSectionAsync("fixer");
            await ShowSectionAsync("power");
            await ShowSectionAsync("defender");
            await ShowSectionAsync("restore");
            _sub = "Služby"; await ShowSectionAsync("components");
            _sub = "Task Scheduler"; await ShowSectionAsync("components");
            await ShowSectionAsync("debloat");
            await RunNeutralStartupTitlebarSmokeAsync();
            LogService.Info("release-ui-smoke", $"THEME_VARIANTS_AND_NAVIGATION_OK ms={themeVariantSmokeSw.ElapsedMilliseconds} themes={themes.Length}");
            LogService.Info("THEME_RENDER_SMOKE_OK");
        }
        finally
        {
            _sub = originalSub;
            await ChangeThemeAsync(original);
        }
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
