using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private FrameworkElement BuildNetworkHeroIllustrationPhase()
    {
        var grid = new Grid { Width = 300, Height = 142, HorizontalAlignment = HorizontalAlignment.Right };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        Border Node(string label, string detail)
        {
            var stack = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(OverviewGlowIcon("network", 20, NetworkAccentBrush()));
            stack.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, FontSize = 11, Foreground = TextPrimaryBrush(), HorizontalAlignment = HorizontalAlignment.Center });
            stack.Children.Add(new TextBlock { Text = detail, FontSize = 10.5, Foreground = TextSecondaryBrush(), HorizontalAlignment = HorizontalAlignment.Center });
            return new Border
            {
                Background = SectionCardBackgroundBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.2 : 1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10),
                Child = stack
            };
        }

        FrameworkElement Link()
        {
            var line = new Grid { VerticalAlignment = VerticalAlignment.Center, Height = 20 };
            line.Children.Add(new Border { Height = 2, Background = AccentSoftBrush(), VerticalAlignment = VerticalAlignment.Center });
            line.Children.Add(new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4),
                Background = AccentBrush(), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            return line;
        }

        var pc = Node("PC", "Ethernet");
        Grid.SetColumn(pc, 0); grid.Children.Add(pc);
        var link1 = Link(); Grid.SetColumn(link1, 1); grid.Children.Add(link1);
        var router = Node("ROUTER", "Gateway"); Grid.SetColumn(router, 2); grid.Children.Add(router);
        var link2 = Link(); Grid.SetColumn(link2, 3); grid.Children.Add(link2);
        var internet = Node("INTERNET", "DNS / MTU"); Grid.SetColumn(internet, 4); grid.Children.Add(internet);

        return grid;
    }
}

