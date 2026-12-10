using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Tests production transaction delegates. Does not open or write registry keys.
    internal static async Task RunSettingSyncMutationSmokeAsync()
    {
        CheckSettingSyncDefinitionCases();
        var state = CreateSettingSyncSmokeState();
        await RunSettingSyncMutationCasesAsync(state);
        await RunSettingSyncFaultCasesAsync(state);
    }
}
