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
    internal async Task RunSidebarScrollInputSmokeAsync()
    {
        AppWindow appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_windowHandle));
        SizeInt32 originalSize = appWindow.Size;
        try
        {
            for (int rebuild = 0; rebuild < 2; rebuild++)
            {
                if (rebuild == 1)
                    await ChangeThemeAsync(_themePreference);
                for (int size = 0; size < 2; size++)
                {
                    appWindow.Resize(size == 0 ? new SizeInt32(1320, 860) : new SizeInt32(1100, 650));
                    await Task.Delay(140);
                    for (int i = 0; i < 80 && (!_mainTabsCompleted ||
                        _mainTabsShell?.Child is not ScrollViewer { ViewportHeight: > 0 }); i++)
                        await Task.Delay(25);
                    if (_mainTabsShell?.Child is not ScrollViewer scroll)
                        throw new InvalidOperationException($"Sidebar scroll host missing after theme rebuild={rebuild}.");
                    RootGrid.UpdateLayout();
                    LogService.Info("visual-qa", $"SIDEBAR_SCROLL_GEOMETRY rebuild={rebuild} size={size} root={RootGrid.ActualHeight:0.#} viewport={scroll.ViewportHeight:0.#} extent={scroll.ExtentHeight:0.#} range={scroll.ScrollableHeight:0.#}");
                    if (scroll.VerticalScrollBarVisibility != ScrollBarVisibility.Hidden ||
                        scroll.VerticalScrollMode != ScrollMode.Enabled ||
                        scroll.ViewportHeight < 50 || scroll.ScrollableHeight <= 1 ||
                        scroll.ViewportHeight > RootGrid.ActualHeight)
                        throw new InvalidOperationException($"Sidebar viewport not scrollable rebuild={rebuild} viewport={scroll.ViewportHeight} extent={scroll.ExtentHeight} range={scroll.ScrollableHeight}.");

                    scroll.ChangeView(null, 0, null, true);
                    await Task.Delay(40);
                    double pageOffset = _pageScroll.VerticalOffset;

                    double probeOffset = Math.Min(
                        scroll.ScrollableHeight,
                        Math.Max(24, scroll.ViewportHeight * 0.35));
                    scroll.ChangeView(null, probeOffset, null, true);
                    await Task.Delay(50);
                    double scrollProbe = scroll.VerticalOffset;
                    if (scrollProbe < 1)
                        throw new InvalidOperationException($"Sidebar programmatic scroll did not move rebuild={rebuild} size={size}.");

                    scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
                    await Task.Delay(50);
                    Button last = _categoryButtons[MainSectionItems[^1].Section];
                    var lastOrigin = last.TransformToVisual(scroll).TransformPoint(new Windows.Foundation.Point(0, 0));
                    if (scroll.VerticalOffset < scroll.ScrollableHeight - 2 ||
                        lastOrigin.Y < -2 || lastOrigin.Y + last.ActualHeight > scroll.ViewportHeight + 2)
                        throw new InvalidOperationException($"Last sidebar item not fully reachable rebuild={rebuild} top={lastOrigin.Y} height={last.ActualHeight} viewport={scroll.ViewportHeight}.");

                    scroll.ChangeView(null, 0, null, true);
                    await Task.Delay(50);
                    if (scroll.VerticalOffset > 1 || Math.Abs(_pageScroll.VerticalOffset - pageOffset) > 1)
                        throw new InvalidOperationException("Sidebar scroll did not return to top or leaked into page scrolling.");

                    LogService.Info("visual-qa", $"SIDEBAR_SCROLL_POLICY_OK rebuild={rebuild} size={size} probe={scrollProbe:0.#} lastReachable=true hiddenScrollbar=true pageUnchanged=true");
                }
            }
        }
        finally
        {
            appWindow.Resize(originalSize);
            if (_mainTabsShell?.Child is ScrollViewer current) current.ChangeView(null, 0, null, true);
        }
    }

    internal async Task RunPageScrollInputSmokeAsync()
        {
            await RunPageScrollResizePhaseAAsync();
            await RunSidebarScrollInputSmokeAsync();
            await RunPageScrollSectionsPhaseBAsync();
        }
}
