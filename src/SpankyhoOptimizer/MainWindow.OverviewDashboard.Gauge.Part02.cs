using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Brush BuildCustomTitleBarBackground()
    {
        // In Glass21 the titlebar must be part of the same acrylic surface as the window,
        // not a separate dark strip. The native caption buttons are already transparent.
        if (_darkTheme) return ThemeColor(0, 0, 0, 0);
        var fade = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.SurfaceElevated.R, _themePalette.SurfaceElevated.G, _themePalette.SurfaceElevated.B), Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.Surface.R, _themePalette.Surface.G, _themePalette.Surface.B), Offset = .55 });
        fade.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(255, _themePalette.SurfaceAlt.R, _themePalette.SurfaceAlt.G, _themePalette.SurfaceAlt.B), Offset = 1 });
        return fade;
    }

    private void ActivateCustomTitleBarNow()
    {
        ActivateCustomTitleBarNowPhase();
    }

    private void StageDeferredTitleBarCaptionColors(int generation, int stage)
    {
        if (_windowLifetimeCts.IsCancellationRequested ||
            _startupTitlebarThemeCompleted ||
            generation != _deferredTitleBarVisualsGeneration) return;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            ApplyTitleBarCaptionColorStage(stage);

            // Four native WinRT property writes per UI turn; the final region
            // update gets a separate turn. Native caption and hero drag were
            // installed before any of these deferred visual-only operations.
            if (DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    if (generation != _deferredTitleBarVisualsGeneration) return;
                    if (stage < 2) StageDeferredTitleBarCaptionColors(generation, stage + 1);
                    else FinishDeferredTitleBarVisuals();
                })) return;

            // A teardown race must never leave only half of the native style
            // installed; complete any remaining color groups if still alive.
            if (!_windowLifetimeCts.IsCancellationRequested &&
                generation == _deferredTitleBarVisualsGeneration)
            {
                for (int remaining = stage + 1; remaining < 3; remaining++)
                    ApplyTitleBarCaptionColorStage(remaining);
                FinishDeferredTitleBarVisuals();
            }
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Deferred titlebar caption colors failed", ex);
        }
    }

    // Used synchronously by a user-requested theme switch to avoid a
    // temporarily mismatched native caption; startup uses the two staged
    // dispatcher callbacks instead.
    private void CompleteDeferredTitleBarVisuals()
    {
        if (_startupTitlebarThemeCompleted) return;
        try
        {
            for (int stage = 0; stage < 3; stage++)
                ApplyTitleBarCaptionColorStage(stage);
            FinishDeferredTitleBarVisuals();
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Custom titlebar visuals failed", ex);
        }
    }

    private void ApplyTitleBarCaptionColorStage(int stage)
    {
        ApplyTitleBarCaptionColorStagePhase(stage);
    }

    private void FinishDeferredTitleBarVisuals()
    {
        if (_windowLifetimeCts.IsCancellationRequested || _startupTitlebarThemeCompleted) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            ApplyNativeGlassWindowShape();
            RunWithOverviewPalette(PopulateCustomTitleBarContent);
            Volatile.Write(ref _startupTitlebarThemeCompleted, true);
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Deferred native titlebar shape failed", ex);
        }
    }

    private void PopulateCustomTitleBarContent()
    {
        if (AppTitleBar.ColumnDefinitions.Count != 0 || AppTitleBar.Children.Count != 0) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        AppTitleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AppTitleBar.ColumnDefinitions.Add(new ColumnDefinition());
        long columnsMs = sw.ElapsedMilliseconds;

        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        long brandShellMs = sw.ElapsedMilliseconds - columnsMs;
        _titleBarLogoImage = new Image
        {
            Width = 24,
            Height = 24,
            Stretch = Stretch.Uniform,
            Source = SidebarIconSource("overview")
        };
        long logoMs = sw.ElapsedMilliseconds - columnsMs - brandShellMs;
        brand.Children.Add(_titleBarLogoImage);
        brand.Children.Add(new TextBlock
        {
            Text = "Glass Optimizer",
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Variable Display, Segoe UI"),
            Foreground = TextPrimaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        });
        AppTitleBar.Children.Add(brand);
        ReattachTopUpdaterPillIfNeeded();
        long brandMs = sw.ElapsedMilliseconds - columnsMs - brandShellMs - logoMs;
        StartupDiagnostics.BufferInfo($"TITLEBAR_CONTENT columnsMs={columnsMs} brandShellMs={brandShellMs} logoMs={logoMs} brandMs={brandMs} totalMs={sw.ElapsedMilliseconds}");
    }

    private (double? Percent, double UsedGb, double TotalGb)? _latestOverviewRamSample;

    private static string FormatOverviewRamSummary(
        (double? Percent, double UsedGb, double TotalGb) sample) =>
        sample.Percent is { } percent
            ? $"{sample.UsedGb:0.0} / {sample.TotalGb:0.0} GB \u2022 {percent:0}% vyu\u017eito"
            : "Telemetrie RAM nedostupná";

    private void UpdateOverviewRamSummary((double? Percent, double UsedGb, double TotalGb) sample)
    {
        string summary = FormatOverviewRamSummary(sample);
        if (_overviewTextRefs != null) SetOverviewTextIfChanged(_overviewTextRefs.Ram, summary);
        if (_ramGauge != null) SetOverviewTextIfChanged(_ramGauge.SecondaryText, summary);
    }

    private async Task StartLiveMetricsAfterFirstRenderAsync()
    {
        CancellationToken windowToken = _windowLifetimeCts.Token;
        try
        {
            // Prime the cheap CPU delta counter after first paint, then start the worker on the
            // next UI turn. Avoid the previous 220+260 ms staged timer without moving PDH work to UI.
            await Task.Yield();
            windowToken.ThrowIfCancellationRequested();
            if (_liveMetricsCts != null) return;
            _ = ReadCpuUsage();
            await Task.Delay(90, windowToken).ConfigureAwait(false);
            if (_liveMetricsCts != null || windowToken.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (!windowToken.IsCancellationRequested)
                    StartLiveMetricsLoop();
            });
        }
        catch (OperationCanceledException) when (windowToken.IsCancellationRequested)
        {
            // Normal window shutdown before the deferred metrics worker starts.
        }
    }

    private void StartLiveMetricsLoop()
    {
        if (_windowLifetimeCts.IsCancellationRequested) return;
        _liveMetricsCts?.Cancel();
        _liveMetricsCts?.Dispose();
        _liveMetricsCts = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
        var token = _liveMetricsCts.Token;
        SafeTaskService.Forget(
            Task.Run(() => RunLiveMetricsLoopAsync(token), token),
            "performance",
            "Live system metrics");
    }

    private void SignalLiveMetricsWake()
    {
        if (_windowLifetimeCts.IsCancellationRequested) return;
        try { _liveMetricsWake.Release(); }
        catch (SemaphoreFullException) { } // collapse repeated focus/navigation events
    }
}
