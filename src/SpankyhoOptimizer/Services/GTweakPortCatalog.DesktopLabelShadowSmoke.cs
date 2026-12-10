using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Exact production transaction; all dependencies are simulated.
    internal static async Task RunDesktopLabelShadowMutationSmokeAsync()
    {
        var state = CreateDesktopLabelShadowSmokeState();
        await RunDesktopLabelShadowMutationCasesAsync(state);
        await RunDesktopLabelShadowFaultCasesAsync(state);
    }
}
