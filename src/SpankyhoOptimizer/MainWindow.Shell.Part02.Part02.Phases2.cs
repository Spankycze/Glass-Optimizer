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

    private Border BuildActionBarPhase()
    {
        var bar = new Border
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(28, 0, 28, 16),
            Padding = new Thickness(16, 9, 10, 9),
            CornerRadius = new CornerRadius(18),
            Background = _darkTheme ? GlassSurfaceElevatedBrush() : SurfaceElevatedBrush(),
            BorderBrush = _darkTheme ? GlassBlueEdgeBrush() : BorderThemeBrush(),
            BorderThickness = new Thickness(1)
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        DirtyText = new TextBlock { FontSize = 14, Text = "Nevyřízené změny", Foreground = TextPrimaryBrush(), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(DirtyText);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var discard = new Button { Content = "Zrušit" };
        ApplyPillButtonAppearance(discard);
        ApplyMaterialButtonAppearance(discard);
        discard.MinWidth = 100;
        AttachHoverMotion(discard, 1.008f);
        discard.Click += Discard_Click;
        var apply = new Button { Content = "Použít změny" };
        ApplyPillButtonAppearance(apply);
        ApplyMaterialButtonAppearance(apply, primary: true);
        apply.BorderBrush = _darkTheme ? GlassBlueEdgeBrush() : ButtonVioletBorderBrush();
        apply.Foreground = _darkTheme ? ThemeColor(246,250,255) : TextPrimaryBrush();
        apply.MinWidth = 140;
        AttachHoverMotion(apply, 1.012f);
        apply.Click += Apply_Click;
        actions.Children.Add(discard); actions.Children.Add(apply);
        Grid.SetColumn(actions, 1); grid.Children.Add(actions);
        bar.Child = grid;
        return bar;
    }
}

