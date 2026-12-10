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

}
