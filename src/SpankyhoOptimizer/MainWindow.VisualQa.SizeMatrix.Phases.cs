using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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

    private async Task<(AppWindow AppWindow, SizeInt32 OriginalSize, string OriginalSection, string? OriginalSub, List<string> Failures, List<string> Warnings, SizeInt32[] Sizes, string[] Sections)> RunVisualSizeMatrixSetupPhaseAsync()
    {
        await RunDeferredTitlebarSmokeAsync();
        AppWindow appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_windowHandle));
        SizeInt32 originalSize = appWindow.Size;
        string originalSection = _section;
        string? originalSub = _sub;
        var failures = new List<string>();
        var warnings = new List<string>();

            var sizes = new[]
            {
                new SizeInt32(980, 680),
                new SizeInt32(1320, 860),
                new SizeInt32(1600, 1000)
            };
            string[] sections = { "overview", "system", "network", "settings" };
        return (appWindow, originalSize, originalSection, originalSub, failures, warnings, sizes, sections);
    }

    private async Task RunVisualSizeMatrixLoopPhaseAsync(AppWindow appWindow, SizeInt32[] sizes, string[] sections, List<string> failures, List<string> warnings)
    {
            foreach (SizeInt32 size in sizes)
            {
                appWindow.Resize(size);
                await Task.Delay(120);
                foreach (string section in sections)
                {
                    _sub = null;
                    await ShowSectionAsync(section);
                    await WaitForPageScrollPolicyStableAsync();
                    if (section == "system")
                        await WaitForDeferredVirtualGroupsAsync("system");
                    AuditVisualTree(RootGrid, $"{section}@{size.Width}x{size.Height}", failures, warnings);
                    VerifyUiTypography(RootGrid, section == "system");
                    // One owner for padding across both the resize handler
                    // and section navigation. Previously a 16px compact write
                    // was immediately overwritten with 24px in the same turn.
                    double expectedSide = ShellViewportPaddingPolicy.IsCompact(RootGrid.ActualWidth) ? 16d : 24d;
                    var padding = PageHost.Padding;
                    if (Math.Abs(padding.Left - expectedSide) > .1 ||
                        Math.Abs(padding.Right - expectedSide) > .1 ||
                        Math.Abs(padding.Top - (section == "overview" ? 8d : 24d)) > .1 ||
                        Math.Abs(padding.Bottom - (section == "overview" ? 10d : 24d)) > .1)
                        failures.Add($"{section}@{size.Width}x{size.Height}: inconsistent responsive padding={padding.Left:0.#}/{padding.Top:0.#}/{padding.Right:0.#}/{padding.Bottom:0.#}, expectedSide={expectedSide:0.#}.");
                    if (UseGlassChrome) VerifyRoundedGlassWindow();

                    bool verticalOverflow = PageHost.ActualHeight > _pageScroll.ViewportHeight + 1.0;
                    ScrollMode expectedVertical = verticalOverflow ? ScrollMode.Enabled : ScrollMode.Disabled;
                    if (_pageScroll.VerticalScrollMode != expectedVertical)
                    {
                        // The virtualized System page can finish a deferred layout
                        // after the initial stable check. Recheck the real policy
                        // after its coalesced refresh; never silently ignore a
                        // persistent vertical overflow or stuck scroll state.
                        SchedulePageScrollPolicyRefresh();
                        await WaitForPageScrollPolicyStableAsync(1200);
                        verticalOverflow = PageHost.ActualHeight > _pageScroll.ViewportHeight + 1.0;
                        expectedVertical = verticalOverflow ? ScrollMode.Enabled : ScrollMode.Disabled;
                    }
                    if (_pageScroll.VerticalScrollMode != expectedVertical)
                        failures.Add($"{section}@{size.Width}x{size.Height}: vertical-scroll-policy actual={_pageScroll.VerticalScrollMode} expected={expectedVertical}");
                    if (_pageScroll.ScrollableWidth > 1.0)
                        failures.Add($"{section}@{size.Width}x{size.Height}: horizontal-overflow {_pageScroll.ScrollableWidth:0.##}px");

                    LogService.Info("visual-qa",
                        $"SIZE_MATRIX_METRICS section={section} size={size.Width}x{size.Height} viewport={_pageScroll.ViewportWidth:0.##}x{_pageScroll.ViewportHeight:0.##} pageHost={PageHost.ActualWidth:0.##}x{PageHost.ActualHeight:0.##} content={ContentStack.ActualWidth:0.##}x{ContentStack.ActualHeight:0.##} scrollable={_pageScroll.ScrollableWidth:0.##}x{_pageScroll.ScrollableHeight:0.##} mode={_pageScroll.VerticalScrollMode}");
                    if (failures.Count > 0)
                        throw new InvalidOperationException("Visual size regression: " + string.Join(" | ", failures.Take(12)));
                }
            }
    }
}

