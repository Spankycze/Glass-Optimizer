using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task WarmStartupMetadataAfterFirstRenderAsync()
    {
        CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            await Task.Delay(450, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;
            PersistentHardwareCacheService.QueueJsonMetadataWarmup();
            SystemInfoService.QueueNetworkSummaryWarmup();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }

    private async Task CleanupPendingExostenzaAfterFirstRenderAsync()
    {
        CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            await Task.Delay(250, token).ConfigureAwait(false);
            string? state = await GpuDriverService.ReconcilePendingExostenzaAsync(token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(state))
                LogService.Info("drivers", "EXOSTENZA_STARTUP_RECONCILE " + state);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Normal window shutdown: never keep driver reconciliation alive past UI lifetime.
        }
    }

    private void ConfigureWindow()
    {
        var phase = Stopwatch.StartNew();
        _windowHandle = WindowNative.GetWindowHandle(this);
        NativeTitleBarService.ApplyClassBackground(_windowHandle, _darkTheme);
        AppWindow fromWindowId = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_windowHandle));
        _cachedCaptionAppWindow = fromWindowId;
        long getWindowMs = phase.ElapsedMilliseconds;
        fromWindowId.Resize(new SizeInt32(1320, 860));
        long resizeOnlyMs = phase.ElapsedMilliseconds;
        long presenterGetMs = resizeOnlyMs;
        long presenterMinimumMs = resizeOnlyMs;
        long presenterFlagsMs = resizeOnlyMs;
        if (fromWindowId.Presenter is OverlappedPresenter startupPresenter)
        {
            presenterGetMs = phase.ElapsedMilliseconds;
            presenterMinimumMs = presenterGetMs;
            startupPresenter.IsMinimizable = true;
            startupPresenter.IsMaximizable = true;
            startupPresenter.IsResizable = true;
            presenterFlagsMs = phase.ElapsedMilliseconds;
        }
        long resizeMs = phase.ElapsedMilliseconds;

        // Keep startup layout native/stable and attach the custom drag region immediately after
        // the first render. Calling SetTitleBar before activation can break the initial content layout.
        var startupTitleBrush = BuildCustomTitleBarBackground();
        long titleBrushBuildMs = phase.ElapsedMilliseconds - resizeMs;
        AppTitleBar.Background = startupTitleBrush;
        long titleBrushSetMs = phase.ElapsedMilliseconds - resizeMs - titleBrushBuildMs;

        // PERF/UI INVARIANT: visible titlebar content is first-frame UI and must never be deferred.
        // Performance audits may defer DWM/caption styling, but NEVER the brand/title children.
        PopulateCustomTitleBarContent();
        _titleContentBuiltSynchronously = AppTitleBar.Children.Count > 0;
        long titleContentMs = phase.ElapsedMilliseconds - resizeMs - titleBrushBuildMs - titleBrushSetMs;

        // Keep native caption extension deferred until after Window.Activate. The custom
        // glass titlebar geometry is already reserved so the shell itself does not relayout.

        // Keep the final glass titlebar geometry visible from the first frame.
        // SetTitleBar/caption colors can wait for activation; visible title children cannot.
        AppTitleBar.Visibility = Visibility.Visible;
        HeaderCard.Margin = new Thickness(0);

        // First-frame invariant: visible custom titlebar content and final glass geometry are
        // already present. The expensive native drag/caption attachment is intentionally queued
        // from RootGrid.Loaded, after Window.Activate returns, so WinUI cold initialization does
        // not block first activation and the header geometry still cannot jump.
        long titleTailMs = phase.ElapsedMilliseconds - resizeMs - titleBrushBuildMs - titleBrushSetMs;
        long titlebarMs = phase.ElapsedMilliseconds;

        StartupDiagnostics.BufferInfo(
            $"CONFIGURE_WINDOW getMs={getWindowMs} resizeOnlyMs={resizeOnlyMs - getWindowMs} presenterGetMs={presenterGetMs - resizeOnlyMs} presenterMinimumMs={presenterMinimumMs - presenterGetMs} presenterFlagsMs={presenterFlagsMs - presenterMinimumMs} resizeMs={resizeMs - getWindowMs} titleBrushBuildMs={titleBrushBuildMs} titleBrushSetMs={titleBrushSetMs} titleContentMs={titleContentMs} titleTailMs={titleTailMs} titlebarMs={titlebarMs - resizeMs} deferredWindowExtras=true totalMs={titlebarMs}");
    }

    private async Task ScheduleDeferredWindowSetupAfterFirstRenderAsync()
    {
        // First paint is already complete when this is scheduled. Yield once and let the
        // dispatcher run icon/min-size setup at low priority instead of adding a visible 650 ms lag.
        await Task.Yield();
        if (_windowLifetimeCts.IsCancellationRequested) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_windowLifetimeCts.IsCancellationRequested) return;
            CompleteDeferredWindowSetup();
            QueueGpuIntroPrewarm();
        });
    }

    private void CompleteDeferredWindowSetup()
    {
        if (_deferredWindowSetupCompleted) return;
        _deferredWindowSetupCompleted = true;
        var phase = Stopwatch.StartNew();
        try
        {
            AppWindow appWindow = _cachedCaptionAppWindow ??
                AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(
                    _windowHandle != IntPtr.Zero ? _windowHandle : WindowNative.GetWindowHandle(this)));
            _cachedCaptionAppWindow = appWindow;
            long getMs = phase.ElapsedMilliseconds;
            appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
            long iconMs = phase.ElapsedMilliseconds;
            if (appWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = 980;
                presenter.PreferredMinimumHeight = 680;
            }
            long presenterMs = phase.ElapsedMilliseconds;
        }
        catch (Exception ex)
        {
            _deferredWindowSetupCompleted = false;
            LogService.Error("window", "Deferred window setup failed", ex);
        }
    }

    internal async Task RunDeferredWindowSetupSmokeAsync()
    {
        for (int i = 0; i < 20 && !_deferredWindowSetupCompleted; i++)
            await Task.Delay(25);
        if (!_deferredWindowSetupCompleted)
            throw new InvalidOperationException("Deferred window setup did not complete.");

        AppWindow appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(this)));
        if (appWindow.Presenter is not OverlappedPresenter presenter ||
            presenter.PreferredMinimumWidth != 980 || presenter.PreferredMinimumHeight != 680 ||
            !presenter.IsMinimizable || !presenter.IsMaximizable || !presenter.IsResizable)
            throw new InvalidOperationException("Deferred window presenter state mismatch.");

        LogService.Info("WINDOW_SETUP_DEFERRED_SMOKE_OK");
    }

    internal async Task RunDeferredTitlebarSmokeAsync()
    {
        // PERF/UI REGRESSION GUARD: brand/title content must exist before deferred caption work.
        if (!_titleContentBuiltSynchronously || AppTitleBar.Children.Count == 0)
            throw new InvalidOperationException("Titlebar visible content was deferred; first-frame title invariant broken.");

        for (int i = 0; i < 40 && !_startupTitlebarThemeCompleted; i++)
            await Task.Delay(25);
        if (!_startupTitlebarThemeCompleted)
            throw new InvalidOperationException("Startup titlebar theme did not complete.");
        if (_startupTitlebarNativeApplied)
            throw new InvalidOperationException("Opaque native DWM titlebar path unexpectedly replaced the custom caption.");
        if (!_customTitleBarPrimed)
            throw new InvalidOperationException("Custom titlebar was not primed after activation.");
        if (AppTitleBar.Visibility != Visibility.Visible || AppTitleBar.Children.Count == 0)
            throw new InvalidOperationException("Custom titlebar content is missing.");
        if (_darkTheme &&
            (Math.Abs(AppTitleBar.Height - ShellTitleBarHeight) > 0.1 ||
             Math.Abs(AppTitleBar.Padding.Left - 20d) > 0.1))
            throw new InvalidOperationException(
                $"Glass titlebar first-frame geometry mismatch: height={AppTitleBar.Height:0.##}/{ShellTitleBarHeight:0.##}, leftPadding={AppTitleBar.Padding.Left:0.##}/20.");

        double headerHeight = HeaderCard.Height;
        double pageTop = _pageScroll?.Margin.Top ?? -1;
        double rootWidth = RootGrid.ActualWidth;
        double rootHeight = RootGrid.ActualHeight;
        await Task.Delay(120);
        double afterHeaderHeight = HeaderCard.Height;
        double afterPageTop = _pageScroll?.Margin.Top ?? -1;
        double afterRootWidth = RootGrid.ActualWidth;
        double afterRootHeight = RootGrid.ActualHeight;
        if (Math.Abs(afterHeaderHeight - headerHeight) > 0.5 ||
            Math.Abs(afterPageTop - pageTop) > 0.5)
        {
            LogService.Info("performance",
                $"TITLEBAR_GEOMETRY_DRIFT header={headerHeight:0.##}->{afterHeaderHeight:0.##} pageTop={pageTop:0.##}->{afterPageTop:0.##} root={rootWidth:0.##}x{rootHeight:0.##}->{afterRootWidth:0.##}x{afterRootHeight:0.##}");
            throw new InvalidOperationException("Titlebar/header geometry changed after first render.");
        }

        if (_heroImageFrame == null ||
            Math.Abs(_heroImageFrame.Margin.Top) > 0.1 ||
            Math.Abs(_heroImageFrame.Height - HeaderCard.Height) > 0.5)
            throw new InvalidOperationException(
                $"Hero/titlebar seam invariant broken: heroTop={_heroImageFrame?.Margin.Top ?? -1:0.##} heroH={_heroImageFrame?.Height:0.##}/{HeaderCard.Height:0.##}.");
        // Native hit-testing must cover the hero without stealing sidebar
        // navigation or Windows caption buttons after titlebar registration.
        VerifyHeroDragRegions();

        LogService.Info("TITLEBAR_STABLE_SMOKE_OK customTransparent=true syncActivation=true stableGeometry=true heroUnderTitlebar=true");
    }

    private void ApplyWindowTitleBarTheme()
    {
        _ = Interlocked.Increment(ref _titlebarThemeGeneration);
        var sw = Stopwatch.StartNew();
        try
        {
            IntPtr hwnd = _windowHandle != IntPtr.Zero ? _windowHandle : WindowNative.GetWindowHandle(this);
            AppWindow appWindow = _cachedCaptionAppWindow ??
                AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _cachedCaptionAppWindow = appWindow;
            var tb = _cachedCaptionTitleBar ?? appWindow.TitleBar;
            _cachedCaptionTitleBar = tb;
            var transparent = ColorHelper.FromArgb(0, 0, 0, 0);
            var titleFg = ColorHelper.FromArgb(255, _themePalette.TextPrimary.R, _themePalette.TextPrimary.G, _themePalette.TextPrimary.B);
            var inactiveFg = ColorHelper.FromArgb(255, _themePalette.TextSecondary.R, _themePalette.TextSecondary.G, _themePalette.TextSecondary.B);
            var hoverBg = ColorHelper.FromArgb(48, _themePalette.SurfaceElevated.R, _themePalette.SurfaceElevated.G, _themePalette.SurfaceElevated.B);
            var pressedBg = ColorHelper.FromArgb(76, _themePalette.Border.R, _themePalette.Border.G, _themePalette.Border.B);

            bool extensionChanged = !tb.ExtendsContentIntoTitleBar;
            if (extensionChanged)
                tb.ExtendsContentIntoTitleBar = true;

            var signature = (Foreground: titleFg, Inactive: inactiveFg,
                Hover: hoverBg, Pressed: pressedBg);
            bool colorsChanged = extensionChanged ||
                _appliedNativeCaptionColors is not { } previous ||
                !previous.Equals(signature);
            if (colorsChanged)
            {
                // DWM handles active/inactive titlebar transitions using the
                // values already set below; activation must not resend the same
                // 12 expensive native WinRT writes for an unchanged palette.
                tb.BackgroundColor = transparent;
                tb.ForegroundColor = titleFg;
                tb.ButtonBackgroundColor = transparent;
                tb.ButtonInactiveBackgroundColor = transparent;
                tb.ButtonForegroundColor = titleFg;
                tb.ButtonInactiveForegroundColor = inactiveFg;
                tb.ButtonHoverBackgroundColor = hoverBg;
                tb.ButtonHoverForegroundColor = titleFg;
                tb.ButtonPressedBackgroundColor = pressedBg;
                tb.ButtonPressedForegroundColor = titleFg;
                tb.InactiveBackgroundColor = transparent;
                tb.InactiveForegroundColor = inactiveFg;
                _appliedNativeCaptionColors = signature;
                _nativeCaptionColorApplyCount++;
            }
            else
            {
                _nativeCaptionColorSkipCount++;
            }

            // Keep native glass/rounded-corner policy repair on a real
            // activation, even when colors are already correct.
            ApplyNativeGlassWindowShape();
            _startupTitlebarNativeApplied = false;
            _startupTitlebarThemeCompleted = true;
            LogService.Info("performance",
                $"TITLEBAR_CUSTOM_THEME_APPLY colorsChanged={colorsChanged} extended={extensionChanged} totalMs={sw.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            LogService.Error("theme", "Custom titlebar styling failed", ex);
        }
    }
}
