using System;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private Border BuildBlackOverviewHeaderPhase()
    {
        PageSubtitle = new TextBlock
        {
            Text = "Výkon, hardware a stav systému na jednom místě",
            FontSize = 13,
            LineHeight = 18,
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        HeroTextPanel.Children.Add(PageTitle);
        HeroTextPanel.Children.Add(PageSubtitle);

        var body = new Grid { Margin = new Thickness(26, _darkTheme ? 41 : 36, 20, 15) };
        body.Children.Add(HeroTextPanel);
        var frame = new Border { Background = UseGlassChrome ? ThemeColor(0,0,0,0) : SurfaceAltBrush(), Child = body, IsHitTestVisible = false };
        _heroImageFrame = frame;
        var root = new Grid(); root.Children.Add(frame);
        _heroActionButtonReady = true;
        return new Border { Background = UseGlassChrome ? ThemeColor(0,0,0,0) : SurfaceAltBrush(), Child = root };
    }
}
