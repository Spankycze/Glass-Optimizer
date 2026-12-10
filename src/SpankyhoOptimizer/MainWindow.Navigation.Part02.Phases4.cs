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

    private void ApplyPageScrollPolicyNowPhase()
    {
        if (_pageScroll == null || PageHost == null) return;

        double viewport = _pageScroll.ViewportHeight;
        double contentHeight = MeasurePageContentExtentHeight();
        if (viewport <= 0 || contentHeight <= 0) return;

        // Overview must use the entire available page, not stop at the
        // former 752px layout. Fit only after all nine cards are hydrated.
        // No extra timer: reuse the existing coalesced scroll-policy pass.
        // WinUI may consume part of a size change inside minimum-height
        // cards on the first measure. Three bounded layout passes converge
        // without a per-frame timer or continuously polling the UI tree.
        int fitPasses = 0;
        long slowestLayoutMs = 0;
        var fitTiming = System.Diagnostics.Stopwatch.StartNew();
        for (int pass = 0; pass < 3 &&
             FitReferenceOverviewToViewport(viewport, contentHeight); pass++)
        {
            long beforeLayout = fitTiming.ElapsedMilliseconds;
            PageHost.UpdateLayout();
            slowestLayoutMs = Math.Max(slowestLayoutMs, fitTiming.ElapsedMilliseconds - beforeLayout);
            contentHeight = MeasurePageContentExtentHeight();
            fitPasses++;
        }
        long fitTotalMs = fitTiming.ElapsedMilliseconds;
        if (fitTotalMs >= 8 || slowestLayoutMs >= 8)
            LogService.Info("performance",
                $"PAGE_SCROLL_FIT section={_section} passes={fitPasses} totalMs={fitTotalMs} " +
                $"maxLayoutMs={slowestLayoutMs} viewport={viewport:0.#} content={contentHeight:0.#}");

        bool overflow = contentHeight > viewport + 1.0;
        ScrollMode target = overflow ? ScrollMode.Enabled : ScrollMode.Disabled;
        if (_pageScroll.VerticalScrollMode != target)
        {
            _pageScroll.VerticalScrollMode = target;
        }
    }
}

