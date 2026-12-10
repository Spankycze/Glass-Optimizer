using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunThemeFaultCasesAsync(ThemeModeSmokeState state)
    {
        await RunThemeFaultCasesPartAAsync(state);
        await RunThemeFaultCasesPartBAsync(state);
    }
}

