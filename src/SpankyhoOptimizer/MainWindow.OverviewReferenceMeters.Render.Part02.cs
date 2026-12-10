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
        var row = BuildReferenceSystemCardPhase(refs);
        BuildReferenceOptimizerCardPhase(refs, uptime, row);
        BuildReferenceChangelogCardPhase(row);
        return row;
    }

}
