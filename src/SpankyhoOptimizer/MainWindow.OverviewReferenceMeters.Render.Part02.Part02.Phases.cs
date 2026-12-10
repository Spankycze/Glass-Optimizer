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

    private (Grid Root, Grid Display) BuildReferenceMainChartSetupPhase()
    {
        _referenceLastHeaderTextKey = null;
        _referenceLeftLastLit = -1;
        // A rebuilt Overview must not retain the old WinUI grid elements.
        _referencePlotGridLines.Clear();
        _referenceVerticalGridLines.Clear();
        _referenceGridWidth = double.NaN;
        _referenceGridHeight = double.NaN;
        var root=new Grid { Padding=new Thickness(14,11,14,10),MinHeight=163 };
        root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(41)});
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(18)});
        var head=new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var chartHeading = new StackPanel { Orientation=Orientation.Horizontal,
            Spacing=8, VerticalAlignment=VerticalAlignment.Center };
        chartHeading.Children.Add(SectionIcon("performance",21));
        chartHeading.Children.Add(ReferenceText("Výkon systému",19,
            ReferenceColor(236,246,255),true));
        head.Children.Add(chartHeading);
        var stats=new StackPanel{Orientation=Orientation.Horizontal,Spacing=9,
            VerticalAlignment=VerticalAlignment.Center};
        void AddStat(string name, SolidColorBrush color, out TextBlock text)
        {
            if(stats.Children.Count!=0)
                stats.Children.Add(ReferenceText("│",12,ReferenceColor(93,137,186)));
            stats.Children.Add(ReferenceText(name,11,ReferenceColor(188,210,236)));
            text=ReferenceText("—",12,color,true);stats.Children.Add(text);
        }
        AddStat("CPU",ReferenceColor(15,202,255),out _referenceChartCpu!);
        AddStat("RAM",ReferenceColor(129,113,255),out _referenceChartRam!);
        AddStat("GPU",ReferenceColor(231,81,238),out _referenceChartGpu!);
        AddStat("DISK",ReferenceColor(37,221,125),out _referenceChartDisk!);
        AddStat("SÍŤ",ReferenceColor(70,159,255),out _referenceChartNetwork!);
        Grid.SetColumn(stats,1);head.Children.Add(stats);root.Children.Add(head);

        var display=new Grid{ColumnSpacing=12};
        display.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(67)});
        display.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(38)});
        display.ColumnDefinitions.Add(new ColumnDefinition());
        var meter=new StackPanel{Spacing=1,VerticalAlignment=VerticalAlignment.Center};
        _referenceLeftBlocks = new Border[12];
        for(int i=0;i<12;i++){
            var segment=new Border{
                Height=5,Width=36,CornerRadius=new CornerRadius(2),
                Background=ReferenceColor(0,190,255),
                Opacity=.12
            };
            _referenceLeftBlocks[i] = segment;
            meter.Children.Add(segment);
        }
        _referenceLeftUsage=ReferenceText("—",17,ReferenceColor(200,238,255),true);
        _referenceLeftUsage.Margin=new Thickness(0,4,0,0);
        meter.Children.Add(_referenceLeftUsage);
        meter.Children.Add(ReferenceText("Využití celkem",10.5,ReferenceColor(153,182,212)));
        Grid.SetColumn(meter,0);display.Children.Add(meter);
        return (root, display);
    }

    private Border BuildReferenceMainChartPlotPhase(Grid root, Grid display)
    {
        var yTicks = new Canvas { Height = ReferenceBasePlotHeight };
        _referencePlotYTicksHost = yTicks;
        _referencePlotYTickLabels = new TextBlock[5];
        string[] tickLabels = { "100 %", "75 %", "50 %", "25 %", "0 %" };
        for (int i = 0; i < tickLabels.Length; i++)
        {
            var tick = ReferenceText(tickLabels[i], 10.5, ReferenceColor(151, 176, 209));
            Canvas.SetTop(tick, i * (ReferenceBasePlotHeight - 16) / 4);
            _referencePlotYTickLabels[i] = tick;
            yTicks.Children.Add(tick);
        }
        Grid.SetColumn(yTicks,1); display.Children.Add(yTicks);

        return BuildReferenceMainChartPlotTailPhase(root, display);
    }
}

