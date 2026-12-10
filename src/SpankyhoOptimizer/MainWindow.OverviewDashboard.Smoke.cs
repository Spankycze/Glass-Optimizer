using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal async Task RunStartupOverviewVisualSmokeAsync()
    {
        await RunStartupOverviewWaitPhaseAsync();
        await RunStartupOverviewGeometryPhaseAsync();
        await RunStartupOverviewFitPhaseAsync();
    }


    private const string OverviewSystemLoading = "●  Načítám systém…";
    private const string OverviewDriverLoading = "●  Načítám ovladač…";


}
