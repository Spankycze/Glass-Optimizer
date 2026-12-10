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

    private Border BuildReferenceTemperatureCardPhase()
    {
        var root = new StackPanel { Spacing = 10, Padding = new Thickness(12, 10, 12, 10) };
        _referenceTemperatureRoot = root;
        _referenceLastRenderedTemperature = null;
        root.Children.Add(ReferenceHeaderIcon("Teplota / Stav systému", ReferenceColor(64,189,255)));
        var grid = new Grid { ColumnSpacing = 8 };
        for(int j=0;j<3;j++)grid.ColumnDefinitions.Add(new ColumnDefinition());
        string[] labels = {"GPU teplota","CPU balíček","Základní deska"};
        var colors = new[] { ReferenceColor(53,227,173), ReferenceColor(255,150,44),
            ReferenceColor(115,177,255) };
        var values = new TextBlock[3];
        _referenceTempBlocks = new Border[3][];
        Array.Fill(_referenceTemperatureLastLit, -1);
        for(int j=0;j<3;j++){
            var stack = new StackPanel { Spacing = 4 };
            values[j]=ReferenceText("—", 19, colors[j],true);
            stack.Children.Add(values[j]);
            stack.Children.Add(ReferenceText(labels[j],10.5,ReferenceColor(194,216,238)));
            var ticks = new Grid { ColumnSpacing = 2, Height = 10 };
            for(int k=0;k<7;k++)ticks.ColumnDefinitions.Add(new ColumnDefinition());
            _referenceTempBlocks[j]=new Border[7];
            for(int k=0;k<7;k++){
                var cell=new Border { Background=colors[j],Opacity=.16,
                    CornerRadius=new CornerRadius(2.5) };
                _referenceTempBlocks[j][k]=cell;Grid.SetColumn(cell,k);ticks.Children.Add(cell);
            }
            stack.Children.Add(ticks); Grid.SetColumn(stack,j);grid.Children.Add(stack);
        }
        _referenceGpuTemperature=values[0];
        _referenceCpuTemperature=values[1];
        _referenceBoardTemperature=values[2];
        root.Children.Add(grid);
        var bottom=new Grid();
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        var stability=ReferenceText("● Senzory: podle dostupnosti", 10.5,
            ReferenceColor(63,220,167));
        _referenceSensorStatusText=stability;
        bottom.Children.Add(stability);
        var fan=ReferenceText("Ventilátory: —", 10.5, ReferenceColor(90,173,245));
        _referenceFanTelemetryText=fan;
        Grid.SetColumn(fan,1);bottom.Children.Add(fan);
        root.Children.Add(bottom);
        var card=ReferenceCard(root, accent: ReferenceColor(90, 155, 240));
        card.Tag="ReferenceOverviewMeter:Temperature";
        return card;
    }
}

