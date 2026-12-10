using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void BuildContextMenuTweaker()
    {
        if (_contextMenuUiCache != null)
        {
            var state = _contextMenuUiCache;
            foreach (var element in state.Elements) AttachCachedElement(element);
            ScheduleContextMenuUiStateRefresh(state);
            return;
        }

        var (perf, cacheStart, contextState, introMs) = BuildContextMenuIntro();
        long toggleMs = BuildContextMenuToggles(contextState, perf, introMs);
        var (essentialToggles, advancedCard, maintenanceCard, toggles, maintenance, maintenanceMs) =
            BuildContextMenuRows(contextState, perf, cacheStart, introMs, toggleMs);
        QueueContextMenuDeferredRows(contextState, essentialToggles, advancedCard, maintenanceCard, toggles, maintenance, maintenanceMs);
    }
}
