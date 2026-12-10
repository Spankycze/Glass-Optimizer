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

    private void ActivateCustomTitleBarNowPhase()
    {
        if (_customTitleBarPrimed) return;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        AppTitleBar.Background = BuildCustomTitleBarBackground();
        long backgroundMs = sw.ElapsedMilliseconds;
        try
        {
            var captionWindow = _cachedCaptionAppWindow ??
                Microsoft.UI.Windowing.AppWindow.GetFromWindowId(
                    Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_windowHandle));
            _cachedCaptionAppWindow = captionWindow;
            var titleBar = _cachedCaptionTitleBar ?? captionWindow.TitleBar;
            _cachedCaptionTitleBar = titleBar;
            // Cold startup must register the native caption before Windows
            // can drag/snap the full Overview hero. The OS reports this flag
            // false here even when early Activated handlers have run; never
            // omit the required native extension on the first frame.
            titleBar.ExtendsContentIntoTitleBar = true;
        }
        catch
        {
            ExtendsContentIntoTitleBar = true;
        }

        long extendMs = sw.ElapsedMilliseconds;
        SetTitleBar(AppTitleBar);
        long setMs = sw.ElapsedMilliseconds;

        AppTitleBar.Visibility = Visibility.Visible;
        HeaderCard.Margin = new Thickness(0);
        _customTitleBarPrimed = true;
        // SetTitleBar may reset the native caption regions after a theme
        // rebuild; invalidate only this small native rectangle signature.
        _heroDragSignature = null;
        // The complete Overview hero is a native caption drag surface;
        // only the top row remains draggable on other pages.
        UpdateHeroDragRegions();

        LogService.Info("performance",
            $"TITLEBAR_ACTIVATE_SYNC backgroundMs={backgroundMs} extendMs={extendMs - backgroundMs} setMs={setMs - extendMs} totalMs={sw.ElapsedMilliseconds} deferredVisuals=true");

        // The brand/drag surface is already visible and interactive. Split
        // native caption color writes and rounded-HRGN repair across dispatcher
        // turns so they do not monopolize the first responsive input frame.
        int generation = ++_deferredTitleBarVisualsGeneration;
        DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => StageDeferredTitleBarCaptionColors(generation, 0));
    }
}

