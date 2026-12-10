using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchPagesAsync(string[] cli)
    {
        if (await DispatchPagesCoreAsync(cli)) return true;
        return await DispatchPagesTailAsync(cli);
    }
}
