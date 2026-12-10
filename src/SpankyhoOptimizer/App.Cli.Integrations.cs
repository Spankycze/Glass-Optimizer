using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task<bool> DispatchIntegrationsAsync(string[] cli)
    {
        if (await DispatchIntegrationsCoreAsync(cli)) return true;
        return await DispatchIntegrationsTailAsync(cli);
    }
}
