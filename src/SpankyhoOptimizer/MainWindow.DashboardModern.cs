using System;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Border BuildModernSectionHero(
        string iconKey,
        string title,
        string subtitle,
        string visualTitle,
        string visualDetail,
        UIElement? actions = null)
    {
        if (UseCompactSectionChrome) return BuildNeutralSectionIntro(title, subtitle, actions);
        var grid = new Grid { ColumnSpacing = 22, MinHeight = 150 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });

        var left = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        left.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        if (actions != null) left.Children.Add(actions);
        grid.Children.Add(left);

        var visualStack = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        visualStack.Children.Add(OverviewGlowIcon(iconKey, 28, PaletteBrush(_themePalette.HeroAccent)));
        return BuildModernSectionHeroPhase(visualTitle, visualDetail, grid, visualStack);
    }
    private FrameworkElement BuildDashboardMetric(
        string label,
        string value,
        string detail,
        string brushKey = "SpankyInfoBrush")
    {
        return BuildDashboardMetricPhase(label, value, detail, brushKey);
    }

    private Grid BuildDashboardMetricGrid(params FrameworkElement[] tiles)
    {
        var grid = new Grid { ColumnSpacing = 7, RowSpacing = 7 };
        foreach (FrameworkElement tile in tiles) grid.Children.Add(tile);

        // A fixed four-column layout clipped labels in the compact window.
        // Reflow existing tiles on resize instead of reconstructing cards,
        // preserving live bindings and keeping UI allocation costs low.
        int currentColumns = -1;
        return BuildDashboardMetricGridPhase(grid, currentColumns, tiles);
    }

    private Border BuildFlatSectionHeader(string title, string subtitle)
    {
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13.5,
            FontWeight = FontWeights.Bold,
            Foreground = TextPrimaryBrush()
        });
        text.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = UseCompactSectionChrome ? 12 : 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        // A single quiet divider and a clear two-line hierarchy instead of
        // the old colored rail and nested decorative heading surface.
        return new Border
        {
            Tag = "flat-section-heading",
            Margin = new Thickness(0, 8, 0, 5),
            Padding = new Thickness(4, 6, 4, 8),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = SectionBorderBrush(),
            Background = null,
            Child = text
        };
    }

    private Border BuildDashboardExpander(string title, string subtitle, UIElement content, bool expanded = false)
    {
        var header = new StackPanel { Spacing = 3 };
        header.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 14.5,
            FontWeight = FontWeights.Bold,
            Foreground = TextPrimaryBrush()
        });
        header.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 12,
            Foreground = _darkTheme ? ThemeColor(184, 192, 205) : TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });
        return BuildDashboardExpanderPhase(content, expanded, header);
    }
}
