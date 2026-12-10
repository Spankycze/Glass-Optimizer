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

public sealed partial class MainWindow
{
    private static async Task DisposeNavigationCancellationAsync(
        CancellationTokenSource cts,
        Task cancellation)
    {
        try
        {
            await cancellation.ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    public Task NavigateExternalAsync(string key) => ShowSectionAsync(key);

    private void EnsureVisibleSectionLayout(string section, bool contentHostAlreadyReset = false)
    {
        if (_pageScroll == null || _contentLayerHost == null || RootGrid == null) return;

        // Persistent UI must never retain handoff-compositor opacity/scale state.
        // The start of this navigation already reset its original host. Only
        // skip a second reset if the same loaded host is still attached here.
        // Independent layout-repair callers use the default full reset.
        if (!contentHostAlreadyReset && ContentStack?.IsLoaded == true)
            ResetMotionVisual(ContentStack);
        if (_mainTabsShell?.IsLoaded == true) ResetMotionVisual(_mainTabsShell);
        if (HeaderCard?.IsLoaded == true) ResetMotionVisual(HeaderCard);
        // Selected/previous menu buttons have already been reset by UpdateCategorySelection.
        // All remaining persistent sidebar buttons never animate. Avoid 21 unnecessary
        // compositor StopAnimation/Scale/Opacity calls for each navigation.
        EnsureVisibleSectionLayoutPhase(section);
    }

    private async Task AssertSectionLayoutHealthyAsync(string section)
    {
        if (_pageScroll == null || _contentLayerHost == null || ContentStack == null)
            throw new InvalidOperationException($"{section}: chybí content host.");

        // Some pages (notably Startup/installed-app inventories) attach their first rows
        // asynchronously after navigation. Give the real content tree a short bounded window
        // to materialize, but still fail hard if it stays collapsed/0px.
        await AssertSectionLayoutHealthyAsyncPhase(section);
    }

    private void SchedulePageScrollPolicyRefresh(bool fromResize = false)
    {
        if (_pageScroll == null || PageHost == null ||
            _windowLifetimeCts.IsCancellationRequested) return;

        // Both resize and page hydration can request a potentially expensive
        // three-pass Overview layout. During a real window drag, an explicit
        // navigation/hydration request must NOT bypass the resize quiet period
        // or block pointer input by synchronously invoking UpdateLayout.
        // Without a preceding resize, normal navigation runs on the next tick.
        if (fromResize)
            _lastPageScrollResizeTicks = System.Diagnostics.Stopwatch.GetTimestamp();

        _pageScrollSettleTimer ??= CreatePageScrollSettleTimer();
        if (!_pageScrollSettleTimer.IsEnabled)
            _pageScrollSettleTimer.Start();
    }

    internal static bool PageScrollResizeRefreshDue(TimeSpan sinceLastResize) =>
        sinceLastResize.TotalMilliseconds >= PageScrollResizeQuietMilliseconds;

    private DispatcherTimer CreatePageScrollSettleTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _pageScrollSettleTimerTickHandler = (_, _) =>
        {
            if (_windowLifetimeCts.IsCancellationRequested)
            {
                timer.Stop();
                return;
            }
            TimeSpan sinceResize = _lastPageScrollResizeTicks == 0
                ? TimeSpan.MaxValue
                : System.Diagnostics.Stopwatch.GetElapsedTime(_lastPageScrollResizeTicks);
            if (!PageScrollResizeRefreshDue(sinceResize))
                return;
            timer.Stop();
            _lastPageScrollResizeTicks = 0;
            ApplyPageScrollPolicyNow();
        };
        timer.Tick += _pageScrollSettleTimerTickHandler;
        return timer;
    }

    private double MeasurePageContentExtentHeight()
    {
        if (ContentStack == null || PageHost == null) return 0;

        static double VisibleExtent(Panel panel)
        {
            double total = 0;
            foreach (UIElement child in panel.Children)
            {
                if (child is not FrameworkElement fe || fe.Visibility == Visibility.Collapsed)
                    continue;

                // ActualHeight is stable after layout; DesiredSize is the safer fallback during
                // deferred page hydration. Never use the parent StackPanel's stale stretched slot.
                double h = fe.ActualHeight > 0 ? fe.ActualHeight : fe.DesiredSize.Height;
                total += Math.Max(0, h);
                if (fe.Margin.Top > 0) total += fe.Margin.Top;
                if (fe.Margin.Bottom > 0) total += fe.Margin.Bottom;
            }
            return total;
        }

        double content = VisibleExtent(ContentStack);
        double actions = TopActions is { Visibility: not Visibility.Collapsed } ? VisibleExtent(TopActions) : 0;
        return PageHost.Padding.Top + PageHost.Padding.Bottom + content + actions;
    }

    private void ApplyPageScrollPolicyNow()
    {
        ApplyPageScrollPolicyNowPhase();
    }

    private bool TrySkipRedundantSameSectionNavigation(string key)
    {
        if (!string.Equals(key, _section, StringComparison.OrdinalIgnoreCase) || ContentStack.Children.Count == 0)
            return false;

        if (key == "overview")
            return _cpuGauge != null && _ramGauge != null && _gpuGauge != null && _diskGauge != null;

        // Runtime's interactive controls are intentionally NOT retained when
        // navigating away. While this exact page is already attached, however,
        // a repeat sidebar click should not discard it and re-read all status
        // files or recreate every WinUI toggle. Explicit Refresh forces rebuild.
        if (key == "ai-runtime" && _lastNavigationErrorId == null)
            return ContentStack.Children.OfType<StackPanel>().Any(host =>
                string.Equals(host.Tag as string, "AiRuntimeBodyHost", StringComparison.Ordinal));

        // A repeated Themes click with its current page already attached has no
        // useful work to perform. The 8s absolute cache expiry still handles
        // external wallpaper changes and forces a fresh page when required.
        if (key == "themes" && _themesPageCache is { Count: > 0 } &&
            ThemesCacheLifetimePolicy.IsFresh(_themesPageCacheAtUtc, DateTime.UtcNow, ThemesPageCacheTtl))
            return true;

        return TrySkipRedundantSameSectionNavigationPhase(key);
    }
}
