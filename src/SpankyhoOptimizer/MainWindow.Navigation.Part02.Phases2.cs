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

    private async Task AssertSectionLayoutHealthyAsyncPhase(string section)
    {
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(i == 0 ? 35 : 25);
            EnsureVisibleSectionLayout(section);
            await Task.Yield();

            bool pageReady =
                _pageScroll.Visibility == Visibility.Visible && _pageScroll.Opacity >= 0.99 &&
                _pageScroll.ActualWidth >= 100 && _pageScroll.ActualHeight >= 100;
            bool layerReady =
                _contentLayerHost.Visibility == Visibility.Visible && _contentLayerHost.Opacity >= 0.99 &&
                _contentLayerHost.ActualWidth >= 100 && _contentLayerHost.ActualHeight >= 100;
            bool contentReady =
                ContentStack.IsLoaded && ContentStack.ActualWidth >= 100 && ContentStack.ActualHeight >= 1;
            bool sidebarReady =
                _mainTabsShell != null &&
                _mainTabsShell.Visibility == Visibility.Visible &&
                _mainTabsShell.Opacity >= 0.99 &&
                _mainTabsShell.ActualWidth >= 100 &&
                CategoryBar.Children.Count == MainSectionItems.Length &&
                _categoryButtons.Count == MainSectionItems.Length;

            if (pageReady && layerReady && contentReady && sidebarReady)
                return;
        }

        throw new InvalidOperationException(
            $"{section}: layout se ani po čekání nenačetl. " +
            $"page={_pageScroll.ActualWidth:0.#}x{_pageScroll.ActualHeight:0.#}/op={_pageScroll.Opacity:0.##}, " +
            $"layer={_contentLayerHost.ActualWidth:0.#}x{_contentLayerHost.ActualHeight:0.#}/op={_contentLayerHost.Opacity:0.##}, " +
            $"content={ContentStack.ActualWidth:0.#}x{ContentStack.ActualHeight:0.#}/loaded={ContentStack.IsLoaded}.");
    }
}
