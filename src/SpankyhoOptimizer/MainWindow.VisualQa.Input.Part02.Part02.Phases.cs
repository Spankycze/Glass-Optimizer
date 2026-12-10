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
        var (appWindow, originalSize, originalSection, originalSub) = PageScrollSectionsSetupPhase();
        try
        {
            appWindow.Resize(new SizeInt32(1320, 860));
            await Task.Delay(140);
            await PageScrollSectionsPolicyPhaseAsync();
            await PageScrollSectionsReservedPhaseAsync();
        }
        finally
        {
            appWindow.Resize(originalSize);
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }
}

