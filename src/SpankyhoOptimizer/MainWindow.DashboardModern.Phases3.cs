using System;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border BuildDashboardExpanderPhase(UIElement content, bool expanded, StackPanel header)
    {
        var expander = new Expander
        {
            Header = header,
            IsExpanded = expanded,
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        if (UseGlassChrome)
        {
            expander.Resources["ExpanderHeaderBackground"] = GlassSurfaceLowBrush();
            expander.Resources["ExpanderHeaderBackgroundPointerOver"] = GlassHoverBrush();
            expander.Resources["ExpanderHeaderBackgroundPressed"] = GlassPressedBrush();
            expander.Resources["ExpanderHeaderBorderBrush"] = GlassBorderBrush();
        }
        return BuildDashboardCard(expander, new Thickness(15, 10, 15, 10));
    }
}
