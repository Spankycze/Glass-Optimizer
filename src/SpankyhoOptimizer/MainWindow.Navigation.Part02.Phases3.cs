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

    private void EnsureVisibleSectionLayoutPhase(string section)
    {
        bool needsGeometryRepair =
            double.IsNaN(_pageScroll.Height) || _pageScroll.Height <= 1 ||
            _pageScroll.Visibility != Visibility.Visible ||
            _pageScroll.Opacity < 0.99 ||
            _contentLayerHost.Visibility != Visibility.Visible ||
            _contentLayerHost.Opacity < 0.99;

        if (!needsGeometryRepair) return;

        _pageScroll.Visibility = Visibility.Visible;
        _pageScroll.Opacity = 1;
        _contentLayerHost.Visibility = Visibility.Visible;
        _contentLayerHost.Opacity = 1;
        UpdateRowlessShellGeometry(RootGrid.ActualWidth, null, RootGrid.ActualHeight);
        LogService.Info("navigation",
            $"SECTION_LAYOUT_SELF_HEAL section={section} pageHeight={_pageScroll.Height:0.#} root={RootGrid.ActualWidth:0.#}x{RootGrid.ActualHeight:0.#}");
    }
}
