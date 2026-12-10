using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Border BuildReferenceInlineInfoCard(string name, string icon,
        SolidColorBrush accent, params UIElement[] lines)
    {
        var header=new StackPanel { Orientation=Orientation.Horizontal,Spacing=5 };
        header.Children.Add(SectionIcon(icon,14));
        header.Children.Add(ReferenceText(name,11,ReferenceColor(224,239,255),true));
        var contents=new StackPanel { Spacing=2, Padding=new Thickness(9,7,9,7) };
        contents.Children.Add(header);
        foreach(var line in lines) contents.Children.Add(line);
        var card=ReferenceCard(contents,ReferenceBaseInfoHeight,accent);
        // Shared inline-card geometry. A Grid row may expand when a taller
        // viewport permits more detail; all cards must fill that exact row.
        card.HorizontalAlignment=HorizontalAlignment.Stretch;
        card.VerticalAlignment=VerticalAlignment.Stretch;
        card.Margin=new Thickness(0);
        return card;
    }

    private Border BuildReferenceMainPerformanceChart()
    {
        var (root, display) = BuildReferenceMainChartSetupPhase();
        return BuildReferenceMainChartPlotPhase(root, display);
    }
}
