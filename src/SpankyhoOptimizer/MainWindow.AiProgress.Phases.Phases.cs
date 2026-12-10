using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildAiProgressShellPhase(AiProgressState state, StackPanel middle)
    {
        foreach (var item in state.Selected)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.Children.Add(new TextBlock { Text = item.Label, FontSize = 12.5, Foreground = TextPrimaryBrush(), TextTrimming = TextTrimming.CharacterEllipsis });
            var st = new TextBlock { Text = "Čeká", FontSize = 11.5, Foreground = TextSecondaryBrush() };
            Grid.SetColumn(st, 1); row.Children.Add(st);
            var tm = new TextBlock { Text = "—", FontSize = 11.5, Foreground = TextSecondaryBrush(), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(tm, 2); row.Children.Add(tm);
            state.RowsHost.Children.Add(row);
            state.Rows.Add(new AiProgressRow { Choice = item, Status = st, Time = tm });
        }
        middle.Children.Add(new ScrollViewer { Content = state.RowsHost, MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });

        state.ConsoleText = new TextBlock
        {
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        };
        state.ConsoleScroll = new ScrollViewer
        {
            Content = state.ConsoleText,
            Height = 210,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Background = DialogInnerSurfaceBrush(),
            Padding = new Thickness(12)
        };
        middle.Children.Add(state.ConsoleScroll);
        var middleScroll = DialogScroll(middle); Grid.SetRow(middleScroll, 1); state.Root.Children.Add(middleScroll);
    }
}
