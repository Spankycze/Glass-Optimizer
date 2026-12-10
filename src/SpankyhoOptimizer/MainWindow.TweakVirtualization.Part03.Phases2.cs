using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ScheduleDeferredVirtualGroupsPhase(string section, DeferredVirtualState state, int generation)
    {
        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            // A callback from a previous navigation generation must not clear
            // the queued marker for a newly scheduled batch.
            if (generation != state.Generation) return;
            state.BatchQueued = false;
            if (_section != section || state.RowTemplate == null) return;
            var phase = Stopwatch.StartNew();
            int completed = 0;
            // Detailed stage timing is only needed for opted-in diagnostics
            // and smoke tests, never for a normal navigation hot path.
            bool profileGroups = LogService.PerformanceDiagnosticsEnabled;
            while (completed < 4 && state.Groups.Count > 0)
            {
                var item = state.Groups.Dequeue();
                long beforeGroupMs = profileGroups ? phase.ElapsedMilliseconds : 0;
                // The group is now about to become visible. Evaluate row policy
                // here, not synchronously during the cold navigation's root
                // build; the 26 deferred System groups need no eager refresh.
                foreach (var row in item.Rows) row.Refresh(_tweakViewMode);
                long afterRefreshMs = profileGroups ? phase.ElapsedMilliseconds : 0;
                var header = CreateVirtualGroupHeader(item.Title);
                long afterHeaderMs = profileGroups ? phase.ElapsedMilliseconds : 0;
                var content = CreateVirtualGroupRepeater(item.Rows, state.RowTemplate);
                long afterRepeaterMs = profileGroups ? phase.ElapsedMilliseconds : 0;
                AttachVirtualGroup(item.Target, CreateVirtualGroupExpander(header, content, expanded: true));
                long afterAttachMs = profileGroups ? phase.ElapsedMilliseconds : 0;
                // Only an actual >8ms UI hitch deserves a diagnostic line.
                // Distinguish policy refresh from native template/attach costs.
                if (profileGroups && afterAttachMs - beforeGroupMs >= 8)
                    LogService.Info("performance",
                        $"VIRTUAL_DEFERRED_SLOW_GROUP section={section} title={item.Title} rows={item.Rows.Count} refreshMs={afterRefreshMs-beforeGroupMs} headerMs={afterHeaderMs-afterRefreshMs} repeaterMs={afterRepeaterMs-afterHeaderMs} attachMs={afterAttachMs-afterRepeaterMs} totalMs={afterAttachMs-beforeGroupMs}");
                completed++;
                if (phase.ElapsedMilliseconds >= 3) break;
            }
            if (state.Groups.Count > 0) ScheduleDeferredVirtualGroups(section);
        });
        // If the dispatcher rejects work during navigation/shutdown, allow a
        // future visit to queue the remaining groups rather than staying stuck.
        if (!queued && generation == state.Generation)
            state.BatchQueued = false;
    }
}
