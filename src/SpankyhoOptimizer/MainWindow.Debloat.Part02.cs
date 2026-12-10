using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task BuildDebloatPageAsync(CancellationToken token)
    {
        _debloatActionToken = token;
        var state = new DebloatPageState { Token = token };
        if (TryBuildDebloatLoading(state)) return;
        BuildDebloatRowsPhase(state);
        BuildDebloatShell(state);
        WireDebloatFilters(state);
        BuildDebloatLayoutPhase(state);
    }
}
