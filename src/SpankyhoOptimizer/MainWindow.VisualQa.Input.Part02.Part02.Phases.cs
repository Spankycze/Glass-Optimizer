using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunPageScrollResizePhaseAAsync()
    {
        // Coalescing policy: page hydration must not force synchronous layout
        // while a window resize is still producing SizeChanged events. Once
        // the final resize quiet period expires, a queued pass must execute.
        if (PageScrollResizeRefreshDue(TimeSpan.Zero) ||
            PageScrollResizeRefreshDue(TimeSpan.FromMilliseconds(60)) ||
            PageScrollResizeRefreshDue(TimeSpan.FromMilliseconds(109)) ||
            !PageScrollResizeRefreshDue(TimeSpan.FromMilliseconds(110)) ||
            !PageScrollResizeRefreshDue(TimeSpan.MaxValue))
            throw new InvalidOperationException(
                "Resize quiet-window policy lost coalescing or first-page immediacy.");

        // Scheduling new page content (e.g. metrics added after navigation)
        // cannot restart the native window-resize clock. A real viewport
        // resize still must update it, and subsequent content hydration must
        // leave the recorded timestamp untouched.
        long savedResizeTicks = _lastPageScrollResizeTicks;
        try
        {
            _lastPageScrollResizeTicks = 0;
            SchedulePageScrollPolicyRefresh();
            if (_lastPageScrollResizeTicks != 0)
                throw new InvalidOperationException("Content hydration incorrectly marked a window resize.");
            SchedulePageScrollPolicyRefresh(fromResize: true);
            long nativeResizeTicks = _lastPageScrollResizeTicks;
            if (nativeResizeTicks == 0)
                throw new InvalidOperationException("Actual window resize did not establish a quiet fence.");
            SchedulePageScrollPolicyRefresh();
            if (_lastPageScrollResizeTicks != nativeResizeTicks)
                throw new InvalidOperationException("Content hydration extended active resize quiet fence.");
        }
        finally
        {
            _lastPageScrollResizeTicks = savedResizeTicks;
        }
    }

    private async Task RunPageScrollSectionsPhaseBAsync()
    {
        AppWindow appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_windowHandle));
        SizeInt32 originalSize = appWindow.Size;
        string originalSection = _section;
        string? originalSub = _sub;

        try
        {
            appWindow.Resize(new SizeInt32(1320, 860));
            await Task.Delay(140);

            async Task AssertScrollablePolicyAsync(string section)
            {
                _sub = null;
                await ShowSectionAsync(section);

                for (int i = 0; i < 80; i++)
                {
                    UpdateRowlessShellGeometry();
                    RootGrid.UpdateLayout();
                    if (_pageScroll.ViewportHeight > 0 &&
                        PageHost.ActualHeight > _pageScroll.ViewportHeight + 1)
                        break;
                    await Task.Delay(25);
                }

                ApplyPageScrollPolicyNow();
                await WaitForPageScrollPolicyStableAsync(2000);

                double lastScrollableHeight = -1;
                int stableHeightSamples = 0;
                for (int i = 0; i < 50 && stableHeightSamples < 4; i++)
                {
                    UpdateRowlessShellGeometry();
                    RootGrid.UpdateLayout();
                    double currentScrollableHeight = _pageScroll.ScrollableHeight;
                    if (lastScrollableHeight >= 0 && Math.Abs(currentScrollableHeight - lastScrollableHeight) <= 1)
                        stableHeightSamples++;
                    else
                        stableHeightSamples = 0;
                    lastScrollableHeight = currentScrollableHeight;
                    if (stableHeightSamples < 4)
                        await Task.Delay(50);
                }

                if (_pageScroll.VerticalScrollMode != ScrollMode.Enabled || _pageScroll.ScrollableHeight <= 1)
                    throw new InvalidOperationException(
                        $"{section}: expected a vertically scrollable final page viewport={_pageScroll.ViewportHeight:0.##} height={PageHost.ActualHeight:0.##}.");

                _pageScroll.ChangeView(null, 0, null, true);
                await Task.Delay(35);

                if (!ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.PageDown))
                    throw new InvalidOperationException($"{section}: PageDown policy was not handled.");
                await Task.Delay(45);
                double afterPageDown = _pageScroll.VerticalOffset;
                if (afterPageDown < 1)
                    throw new InvalidOperationException($"{section}: PageDown policy did not move the scroll offset.");

                if (!ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.End))
                    throw new InvalidOperationException($"{section}: End policy was not handled.");
                await Task.Delay(45);
                double afterEnd = _pageScroll.VerticalOffset;
                if (afterEnd < _pageScroll.ScrollableHeight - 3)
                    throw new InvalidOperationException($"{section}: End policy did not reach bottom offset={afterEnd:0.##}/{_pageScroll.ScrollableHeight:0.##}.");

                if (!ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.Home))
                    throw new InvalidOperationException($"{section}: Home policy was not handled.");
                await Task.Delay(45);
                if (_pageScroll.VerticalOffset > 1)
                    throw new InvalidOperationException($"{section}: Home policy did not return to top offset={_pageScroll.VerticalOffset:0.##}.");

                ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.PageDown);
                await Task.Delay(35);
                double beforePageUp = _pageScroll.VerticalOffset;
                if (beforePageUp < 1 || !ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.PageUp))
                    throw new InvalidOperationException($"{section}: PageUp policy precondition failed.");
                await Task.Delay(45);
                if (_pageScroll.VerticalOffset >= beforePageUp)
                    throw new InvalidOperationException($"{section}: PageUp policy did not move upward.");

                LogService.Info("visual-qa",
                    $"PAGE_SCROLL_POLICY section={section} pageDown={afterPageDown:0.##} end={afterEnd:0.##} max={_pageScroll.ScrollableHeight:0.##}");
            }

            await AssertScrollablePolicyAsync("settings");
            await AssertScrollablePolicyAsync("network");

            await ShowSectionAsync("settings");
            await WaitForPageScrollPolicyStableAsync();

            var reservedTextBox = new TextBox { Text = "abcdef", Width = 220 };
            var reservedSlider = new Slider { Minimum = 0, Maximum = 10, Value = 5, Width = 220 };
            ContentStack.Children.Add(reservedTextBox);
            ContentStack.Children.Add(reservedSlider);
            RootGrid.UpdateLayout();

            if (!IsPageScrollKeyReserved(reservedTextBox))
                throw new InvalidOperationException("TextBox is no longer reserved from page Home/End/PageUp/PageDown.");
            if (!IsPageScrollKeyReserved(reservedSlider))
                throw new InvalidOperationException("Slider is no longer reserved from page Home/End/PageUp/PageDown.");

            ContentStack.Children.Remove(reservedTextBox);
            ContentStack.Children.Remove(reservedSlider);
            LogService.Info("visual-qa", "PAGE_SCROLL_RESERVED_POLICY_OK textbox=true slider=true");

            await ShowSectionAsync("overview");
            await WaitForPageScrollPolicyStableAsync();
            string childGeometry = string.Join(";", ContentStack.Children.Select((child, index) =>
                $"{index}:{child.GetType().Name}:{(child as FrameworkElement)?.ActualHeight ?? -1:0.##}:vis={(child as FrameworkElement)?.Visibility}"));
            LogService.Info("visual-qa",
                $"OVERVIEW_SCROLL_GEOMETRY viewport={_pageScroll.ViewportHeight:0.##} content={PageHost.ActualHeight:0.##} stack={ContentStack.ActualHeight:0.##} gauges={_overviewGaugeHost?.ActualHeight ?? -1:0.##} live={_overviewLiveHost?.ActualHeight ?? -1:0.##} compact={_overviewCacheCompact} children={childGeometry}");
            if (_pageScroll.VerticalOffset > 0.5)
                throw new InvalidOperationException($"Navigation did not reset page scroll offset={_pageScroll.VerticalOffset:0.##}.");
            if (_pageScroll.VerticalScrollMode != ScrollMode.Disabled)
                throw new InvalidOperationException($"Overview 1320x860 should not be scrollable mode={_pageScroll.VerticalScrollMode}.");
            if (ApplyPageScrollKeyForPolicy(Windows.System.VirtualKey.PageDown))
                throw new InvalidOperationException("Overview accepted page-scroll input despite fitting the viewport.");
            if (_pageScroll.VerticalOffset > 0.5)
                throw new InvalidOperationException($"Overview moved despite disabled scrolling offset={_pageScroll.VerticalOffset:0.##}.");

            LogService.Info("visual-qa", "PAGE_SCROLL_INPUT_SMOKE_OK policy=true reserved=true hiddenSmoke=true");
        }
        finally
        {
            appWindow.Resize(originalSize);
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }
}

