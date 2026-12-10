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

    internal async Task RunThemeRenderSmokeAsyncPhase(AppThemePreference original, string? originalSub)
    {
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
}
