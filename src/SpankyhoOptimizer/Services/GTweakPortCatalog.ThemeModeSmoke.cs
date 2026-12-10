using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // All production transaction steps here are simulated: zero HKCU writes.
    internal static async Task RunThemeModeMutationSmokeAsync()
    {
        CheckThemeDefinitionCases();
        var state = CreateThemeModeSmokeState();
        await RunThemeMutationCasesAsync(state);
        await RunThemeFaultCasesAsync(state);
    }
}
