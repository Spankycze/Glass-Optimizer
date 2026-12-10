using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Button BuildCommunityCursorCardPhase(CommunityCursorPack pack, Action<CommunityCursorPack, Button> onSelected, StackPanel body)
    {
        body.Children.Add(new TextBlock
        {
            Text = pack.Category + " • " + pack.Author,
            FontSize = 10.5,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 32
        });
        body.Children.Add(new TextBlock
        {
            Text = pack.License,
            FontSize = 10.5,
            Foreground = AccentBrush(),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 28
        });

        var button = new Button
        {
            Content = body,
            Width = 230,
            MinHeight = 142,
            Padding = new Thickness(11),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13)
        };

        AttachHoverMotion(button, 1.01f);
        button.Click += (_, _) => onSelected(pack, button);
        return button;
    }
}
