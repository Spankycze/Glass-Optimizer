using System;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildOptimizationAdvisorValuesPhasePhase(StackPanel root, string current, string recommended, OptimizationAdvisorKind kind)
    {
        var values = new Grid { ColumnSpacing = 6 };
        values.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        values.ColumnDefinitions.Add(new ColumnDefinition());
        values.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        values.ColumnDefinitions.Add(new ColumnDefinition());

        var nowLabel = new TextBlock
        {
            Text = "Teď:",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            VerticalAlignment = VerticalAlignment.Center
        };
        var nowValue = new TextBlock
        {
            Text = current,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        var recommendedLabel = new TextBlock
        {
            Text = kind == OptimizationAdvisorKind.Test ? "Porovnat:" : "Doporučeno:",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextSecondaryBrush(),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var recommendedValue = new TextBlock
        {
            Text = recommended,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextPrimaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        Grid.SetColumn(nowLabel, 0);
        Grid.SetColumn(nowValue, 1);
        Grid.SetColumn(recommendedLabel, 2);
        Grid.SetColumn(recommendedValue, 3);
        values.Children.Add(nowLabel);
        values.Children.Add(nowValue);
        values.Children.Add(recommendedLabel);
        values.Children.Add(recommendedValue);
        root.Children.Add(values);
    }
}

