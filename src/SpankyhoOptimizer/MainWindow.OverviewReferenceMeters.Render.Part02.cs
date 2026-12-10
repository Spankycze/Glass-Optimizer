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
    private void UpdateReferenceNetwork(double down, double up, bool online,
        bool refreshSpark = true, string? adapterName = null)
    {
        if(_referenceNetworkValue==null)return;
        double safeDown = ReferenceSafeRate(down);
        double safeUp = ReferenceSafeRate(up);
        double total = ReferenceNetworkTotal(down, up, online);
        string adapter = adapterName ?? "Připojení";
        var labelState = new ReferenceNetworkTextState(safeDown, safeUp, online, adapter);
        if (_referenceNetworkLastTextState != labelState)
        {
            // Labels depend on rates, connectivity and adapter identity.
            // Preserve the 2-second history/segment updates below even when
            // rates are steady; only skip redundant string formatting.
            _referenceNetworkLastTotalLabel = online ? FormatRate(total) : "—";
            SetOverviewTextIfChanged(_referenceNetworkValue, _referenceNetworkLastTotalLabel);
            SetOverviewTextIfChanged(_referenceNetworkDetail!,
                online ? $"↓ {FormatRate(safeDown)}  |  ↑ {FormatRate(safeUp)}" : "Síť odpojena");
            SetOverviewTextIfChanged(_referenceNetworkFoot!, online ? adapter : "Síť odpojena");
            _referenceNetworkLastTextState = labelState;
        }
        _referenceNetworkSteadySamples = total == _referenceNetworkLastTotal
            ? Math.Min(30, _referenceNetworkSteadySamples + 1) : 1;
        _referenceNetworkLastTotal = total;
        _referenceNetworkHistory.Enqueue(total);
        while(_referenceNetworkHistory.Count>30)_referenceNetworkHistory.Dequeue();
        // Queue<T>.Max() through LINQ boxes its enumerator on every 2s UI tick.
        // A bounded 30-value scan avoids that allocation and preserves the
        // exact maximum even when the former peak just left the queue.
        double max = 1;
        foreach (double reading in _referenceNetworkHistory)
            max = Math.Max(max, reading);
        // Keep speed labels and 22 live segments at 2 seconds. Native 30-point
        // sparkline geometry shares the existing 4-second chart cadence;
        // resize continues to redraw immediately via SizeChanged.
        if (refreshSpark && _referenceNetworkSpark?.Parent is Canvas canvas)
            RenderReferenceNetworkSpark(canvas, max);
        int lit = online?Math.Clamp((int)Math.Round(total/max*22),0,22):0;
        ReferenceUpdateSegments(_referenceNetworkBlocks,lit,ref _referenceNetworkLastLit);
        if (_referenceChartNetwork != null)
            SetOverviewTextIfChanged(_referenceChartNetwork, _referenceNetworkLastTotalLabel);
    }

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

    private Grid BuildReferenceInlineSystemCards(OverviewTextRefs refs, TextBlock uptime)
    {
        // Always visible beneath the six gauges, with no repeated Network card.
        // Three 78px cards take less space than the former 190px Flyout items.
        var row=new Grid { ColumnSpacing=8, MinHeight=78, MaxHeight=82 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());

        refs.Os.FontSize=10.5;
        refs.Os.FontWeight=FontWeights.SemiBold;
        refs.Os.TextWrapping=TextWrapping.NoWrap;
        refs.Os.TextTrimming=TextTrimming.CharacterEllipsis;
        refs.Os.MaxLines=1;
        refs.Board.FontSize=10.5;
        refs.Board.TextWrapping=TextWrapping.NoWrap;
        refs.Board.TextTrimming=TextTrimming.CharacterEllipsis;
        refs.Board.MaxLines=1;
        refs.Power.FontSize = 10.5;
        refs.Power.TextTrimming = TextTrimming.CharacterEllipsis;
        refs.Power.MaxLines = 1;
        refs.Power.Visibility = Visibility.Collapsed;
        var system=BuildReferenceInlineInfoCard("Systém","system",
            ReferenceColor(65,170,255),refs.Os,refs.Board,refs.Power);
        system.Tag="OverviewInlineSystem";
        row.Children.Add(system);

        refs.History.FontSize=10.5;
        refs.History.TextWrapping=TextWrapping.NoWrap;
        refs.History.TextTrimming=TextTrimming.CharacterEllipsis;
        refs.History.MaxLines=1;
        _overviewSystemStatusText=ReferenceText(
            _overviewTextRefs?.SystemStatus??OverviewSystemLoading,10,
            ReferenceColor(152,129,255));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
            _overviewSystemStatusText,"OverviewSystemLoadStatus");
        _overviewDriverStatusText=ReferenceText(
            _overviewTextRefs?.DriverStatus??OverviewDriverLoading,10.5,
            ReferenceColor(163,187,216));
        _overviewDriverStatusText.Visibility = Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
            _overviewDriverStatusText,"OverviewDriverLoadStatus");
        uptime.FontSize=10.5;uptime.TextTrimming=TextTrimming.CharacterEllipsis;
        uptime.MaxLines=1;
        // Keep driver/sensor fields refreshed even though limited vertical room:
        // use a single compact row with status and duration in the UI.
        var state=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
        _overviewSystemStatusText.MaxWidth=95;
        state.Children.Add(_overviewSystemStatusText);
        uptime.MaxWidth=125;
        state.Children.Add(uptime);
        var optimizer=BuildReferenceInlineInfoCard("Stav optimizeru","system",
            ReferenceColor(150,113,255),refs.History,state,_overviewDriverStatusText);
        optimizer.Tag="OverviewInlineOptimizer";
        Grid.SetColumn(optimizer,1);row.Children.Add(optimizer);

        _overviewChangelogCaption=ReferenceText("Celá historie →",10,
            ReferenceColor(140,189,240));
        _overviewHistoryTimes=new TextBlock[4];
        _overviewHistoryRows=new TextBlock[4];
        for(int i=0;i<4;i++)
        {
            _overviewHistoryTimes[i]=ReferenceText("—",10,ReferenceColor(185,205,238),true);
            _overviewHistoryRows[i]=ReferenceText("Načítám…",10,ReferenceColor(162,183,218));
        }
        var latest=new StackPanel{Orientation=Orientation.Horizontal,Spacing=5};
        latest.Children.Add(_overviewHistoryTimes[0]);
        latest.Children.Add(_overviewHistoryRows[0]);
        _overviewInlineSecondHistory = new StackPanel {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Visibility = Visibility.Collapsed
        };
        _overviewInlineSecondHistory.Children.Add(_overviewHistoryTimes[1]);
        _overviewInlineSecondHistory.Children.Add(_overviewHistoryRows[1]);
        var historyCard=BuildReferenceInlineInfoCard("Changelog","fixer",
            ReferenceColor(222,74,219),latest,_overviewInlineSecondHistory,_overviewChangelogCaption);
        historyCard.Tag="OverviewInlineChangelog";
        var action=new Button{
            Background=ThemeColor(0,0,0,0),
            BorderThickness=new Thickness(0),Padding=new Thickness(0),
            Margin=new Thickness(0),MinHeight=ReferenceBaseInfoHeight,
            HorizontalAlignment=HorizontalAlignment.Stretch,
            VerticalAlignment=VerticalAlignment.Stretch,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,
            VerticalContentAlignment=VerticalAlignment.Stretch,
            Content=historyCard,CornerRadius=historyCard.CornerRadius
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(
            action,"OverviewChangelogButton");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(action,"Changelog");
        action.Click+=(_,_)=>SafeTaskService.Forget(
            ShowChangelogPopupAsync(),"overview","Open full history");
        _overviewChangelogAction=action;
        Grid.SetColumn(action,2);row.Children.Add(action);
        return row;
    }

    private Border BuildReferenceMainPerformanceChart()
    {
        // Memoized text belongs to this visual tree, not the prior one.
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

        _referenceCpuPlotHost=new Canvas{Height=ReferenceBasePlotHeight,MinWidth=150,
            Background=ThemeColor(42,3,17,38),
            IsHitTestVisible=false,
            Clip = new RectangleGeometry()
        };
        for(int j=0;j<=4;j++){
            var line=new Line{Stroke=ReferenceColor(38,84,126),
                StrokeThickness=.65,Opacity=.75,Y1=j*24.25,Y2=j*24.25};
            _referenceCpuPlotHost.Children.Add(line);
            _referencePlotGridLines.Add(line);
        }
        // 39 grid lines share ONE UI Path instead of 39 FrameworkElements.
        // Native LineGeometry objects change only when the plot resizes.
        var verticalLines = new GeometryGroup();
        for(int j=1;j<40;j++){
            var vertical = new LineGeometry {
                StartPoint = new Windows.Foundation.Point(0,0),
                EndPoint = new Windows.Foundation.Point(0,99)
            };
            verticalLines.Children.Add(vertical);
            _referenceVerticalGridLines.Add(vertical);
        }
        _referenceCpuPlotHost.Children.Add(new Path {
            Stroke = ReferenceColor(26,69,109), StrokeThickness = .6,
            Opacity = .6, Data = verticalLines, IsHitTestVisible = false
        });
        _referenceCpuArea = new OverviewSegmentedChart(null,
            new LinearGradientBrush {
                StartPoint=new Windows.Foundation.Point(.5,0),
                EndPoint=new Windows.Foundation.Point(.5,1),
                GradientStops = {
                    new GradientStop { Color=Windows.UI.Color.FromArgb(95,0,150,255),Offset=0 },
                    new GradientStop { Color=Windows.UI.Color.FromArgb(32,0,106,220),Offset=.52 },
                    new GradientStop { Color=Windows.UI.Color.FromArgb(0,0,66,165),Offset=1 }
                }
            });
        _referenceCpuGlow = new OverviewSegmentedChart(
            ThemeColor(74,0,170,255));
        _referenceCpuGlow.Visual.StrokeThickness = 7;
        _referenceCpuPlot = new OverviewSegmentedChart(ReferenceColor(0,198,255));
        _referenceCpuPlot.Visual.StrokeThickness = 2.65;
        _referenceCpuPlotHost.Children.Add(_referenceCpuArea.Visual);
        _referenceCpuPlotHost.Children.Add(_referenceCpuGlow.Visual);
        _referenceCpuPlotHost.Children.Add(_referenceCpuPlot.Visual);
        _referenceCpuPlotHost.SizeChanged+=(_,e)=>{
            if(_referenceCpuPlotHost.Clip is RectangleGeometry clip)
                clip.Rect = new Windows.Foundation.Rect(0,0,
                    Math.Max(0,e.NewSize.Width),Math.Max(0,e.NewSize.Height));
            RenderReferenceMainPlot();
        };
        Grid.SetColumn(_referenceCpuPlotHost,2);
        display.Children.Add(_referenceCpuPlotHost);
        Grid.SetRow(display,1);root.Children.Add(display);
        var xCaption=ReferenceText("Posledních 60 sekund",10.5,ReferenceColor(172,198,226));
        xCaption.Margin = new Thickness(138,0,0,0);
        Grid.SetRow(xCaption,2);root.Children.Add(xCaption);
        var card=ReferenceCard(root,168,ReferenceCpuAccent());
        card.Tag="ReferenceOverviewMainChart";
        return card;
    }
}
