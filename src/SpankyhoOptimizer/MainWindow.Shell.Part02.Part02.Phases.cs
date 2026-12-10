using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void AddMainSectionPhase(StackPanel host, string title, string section, System.Diagnostics.Stopwatch firstIconProfile, StackPanel row)
    {
        var button = new Button
        {
            Tag = section,
            Content = row,
            MinHeight = _darkTheme ? 48 : 36,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = _darkTheme ? new Thickness(8, 6, 8, 6) : new Thickness(8, 3, 8, 3),
            CornerRadius = new CornerRadius(_darkTheme ? 20 : 16),
            Background = SidebarButtonBackground(active: false),
            BorderBrush = SidebarButtonBorder(active: false),
            BorderThickness = new Thickness(0),
            Foreground = _darkTheme ? ThemeColor(192,192,192) : TextSecondaryBrush(),
            IsHitTestVisible = true,
            IsEnabled = true
        };
        long buttonMs = firstIconProfile?.ElapsedMilliseconds ?? 0;
        // Stable UI Automation identity for sidebar navigation regardless of visual layout.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, "sidebar-" + section);
        // Share two instance handlers across the entire sidebar instead of capturing
        // 21 different buttons/section strings in 42 long-lived closures.
        button.PointerEntered += OnMainSidebarPointerEntered;
        button.PointerExited += OnMainSidebarPointerExited;
        button.ClickMode = ClickMode.Release;
        button.Click += OnMainSidebarButtonClick;
        // Inactive visuals were already initialized in the Button initializer.
        // Do not reset properties/shadows/transforms again on every cold sidebar build.
        if (string.Equals(section, _section, StringComparison.OrdinalIgnoreCase))
            SetCategoryButtonVisualState(button, active: true, resetMotion: false);
        // All navigation geometry is set at construction. Theme changes still
        // call ApplyGlassNavigationGeometry for existing buttons.
        button.Resources["ButtonBackgroundPointerOver"] = SidebarHoverBackground();
        button.Resources["ButtonBackgroundPressed"] = _darkTheme ? ThemeColor(100, 24, 55, 79) : SurfaceBrush();
        button.Resources["ButtonBorderBrushPointerOver"] = _darkTheme ? GlassEdgeBrush() : BorderThemeBrush();
        // Keep persistent sidebar buttons transform-free; pointer feedback is already handled
        // by their background/border states and must never make menu content disappear.
        _categoryButtons[section] = button;
        host.Children.Add(button);
    }
}
