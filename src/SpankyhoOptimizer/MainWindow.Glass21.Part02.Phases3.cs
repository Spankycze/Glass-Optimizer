using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void UpdateGlassShellPhase(bool glass)
    {
        if (_topUpdaterPill != null)
        {
            _topUpdaterPill.Height = glass ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact;
            _topUpdaterPill.Margin = new Thickness(glass ? 122 : 130, 0, 0, 0);
        }
        RootGrid.Background = glass ? ThemeColor(0,0,0,0) : SurfaceAltBrush();
        _pageScroll.Background = ThemeColor(0,0,0,0);
        PageHost.Background = ThemeColor(0,0,0,0);
        if (_mainTabsShell != null)
        {
            _mainTabsShell.Background = glass ? SidebarGlassBrush() : SurfaceAltBrush();
            _mainTabsShell.Width = ShellSidebarWidth;
            _mainTabsShell.Margin = new Thickness(0, glass ? ShellTitleBarHeight : 38, 0, 0);
            _mainTabsShell.Padding = new Thickness(glass ? 8 : 10, glass ? 14 : 16, glass ? 8 : 10, 14);
            CategoryBar.Spacing = glass ? 4 : 4;
            foreach (var button in _categoryButtons.Values) ApplyGlassNavigationGeometry(button, glass);
            _mainTabsShell.BorderBrush = glass ? ThemeColor(0,0,0,0) : BorderThemeBrush();
            _mainTabsShell.BorderThickness = glass ? new Thickness(0) : new Thickness(0,0,1,0);
        }

        _glassShellAppliedRoot = RootGrid;
        _glassShellAppliedGlassChrome = glass;
    }
}
