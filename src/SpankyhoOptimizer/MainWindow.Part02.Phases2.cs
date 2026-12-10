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

    private void ConfigureWindowPhase(System.Diagnostics.Stopwatch phase, long getWindowMs, long resizeOnlyMs, long presenterGetMs, long presenterMinimumMs, long presenterFlagsMs)
    {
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
}
