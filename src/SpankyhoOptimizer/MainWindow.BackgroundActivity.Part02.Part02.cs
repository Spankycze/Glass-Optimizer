using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    private void RenderBackgroundActivityPanel(
        StackPanel host,
        IReadOnlyList<StartupEntry> startup,
        IReadOnlyList<BackgroundActivityState> states,
        CancellationToken token,
        long scanMs,
        int generation,
        bool runningOnly)
    {
        var render = new BackgroundRenderState
        {
            Host = host, Startup = startup, States = states, Token = token,
            ScanMs = scanMs, Generation = generation, RunningOnly = runningOnly
        };
        BuildBackgroundRenderHeader(render);
        if (BuildBackgroundRenderStats(render)) return;
        BuildBackgroundRenderCards(render);
    }
}
