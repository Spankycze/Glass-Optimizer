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

    private async Task AssertPageScrollablePolicyAsyncPhase(string section)
    {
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
}
