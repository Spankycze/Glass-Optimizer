using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure fault-injection tests run the exact production transaction.
    // No HKCU changes, no Explorer restart and no user-setting modifications.
    internal static async Task RunDesktopIconsMutationSmokeAsync()
    {
        CheckDesktopIconsDefinitionCases();
        var state = CreateDesktopIconsSmokeState();
        await RunDesktopIconsMutationCasesAsync(state);
        await RunDesktopIconsFaultCasesAsync(state);
    }
}
