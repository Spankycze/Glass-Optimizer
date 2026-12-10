using System;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchRepairTailAsync(string[] cli)
    {
        if (await DispatchRepairPhase1Async(cli)) return true;
        if (await DispatchRepairPhase2Async(cli)) return true;
        return await DispatchRepairPhase3Async(cli);
    }
}

