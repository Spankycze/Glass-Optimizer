using System;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchRepairAsync(string[] cli)
    {
        if (await DispatchRepairCoreAsync(cli)) return true;
        return await DispatchRepairTailAsync(cli);
    }
}
