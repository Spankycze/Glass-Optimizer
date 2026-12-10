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
        ConfigureWindowPhase(phase, getWindowMs, resizeOnlyMs, presenterGetMs, presenterMinimumMs, presenterFlagsMs);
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

        await RunDeferredTitlebarSmokeAsyncPhase();
    }

    private void ApplyWindowTitleBarTheme()
    {
        _ = Interlocked.Increment(ref _titlebarThemeGeneration);
        var sw = Stopwatch.StartNew();
        ApplyWindowTitleBarThemePhase(sw);
    }
}