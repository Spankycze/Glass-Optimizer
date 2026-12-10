using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchWorkersAsync(string[] cli)
    {
        if (await DispatchWorkersPhase1Async(cli)) return true;
        if (await DispatchWorkersPhase2Async(cli)) return true;
        return await DispatchWorkersPhase3Async(cli);
    }
}
