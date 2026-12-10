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
    private Expander? _backgroundActivityExpander;
    private Action? _backgroundActivityResume;
    private DateTime _backgroundActivityLoadedAt;
    private StackPanel? _backgroundActivityLoadedHost;
    private bool _backgroundActivityRunningOnly;
    private int _backgroundActivityLoadingGeneration = -1;
    private StackPanel? _backgroundActivityLoadingHost;


    internal async Task RunBackgroundActivityCacheSmokeAsync()
    {
        // Read-only UI path: no preference changes, process termination or
        // Startup registry operations are invoked by this smoke.
        var expander = await CheckBackgroundSetupAsync();
        await CheckBackgroundCancelBeforeAsync();
        await CheckBackgroundCancelQueuedAsync();
        await CheckBackgroundPreferenceAsync();
        var (probeHost, otherHost, sample, changedSample) = CheckBackgroundSampleFreshness();
        CheckBackgroundLoadingGate(probeHost, otherHost);
        CheckBackgroundRefreshGates(expander, sample, changedSample);
        await CheckBackgroundCardsAsync(expander);
        await CheckBackgroundCacheReuseAsync(expander);
    }
}
