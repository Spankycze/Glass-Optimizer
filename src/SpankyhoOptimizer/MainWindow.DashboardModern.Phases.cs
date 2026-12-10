using System;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border BuildModernSectionHeroPhase(string visualTitle, string visualDetail, Grid grid, StackPanel visualStack)
    {
        visualStack.Children.Add(new TextBlock
        {
            Text = visualTitle,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center
        });        visualStack.Children.Add(new TextBlock
        {
            Text = visualDetail,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 220
        });

        var visual = new Border
        {
            Background = SectionCardBackgroundBrush(),
            BorderBrush = SectionBorderBrush(),
            BorderThickness = new Thickness(_darkTheme ? 1.35 : 1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18),
            Child = visualStack
        };
        Grid.SetColumn(visual, 1);
        grid.Children.Add(visual);
        // The fixed 270px decorative panel must not squeeze action buttons
        // and descriptions when the window is narrow. Hide only this visual;
        // keep every real control and status in the primary column.
        bool compactHero = false;
        grid.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width <= 0) return;
            bool narrow = args.NewSize.Width < 640;
            if (compactHero == narrow) return;
            compactHero = narrow;
            visual.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            grid.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 270);
            grid.ColumnSpacing = narrow ? 0 : 22;
            grid.MinHeight = narrow ? 100 : 150;
        };
        return BuildDashboardCard(grid, new Thickness(20, 16, 20, 16));
    }
}
