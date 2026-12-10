using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // This tests production transaction delegates and pure state logic.
    // No real HKCU/HKLM read/write is executed by these fixtures.
    internal static async Task RunStartLayoutMutationSmokeAsync()
    {
        CheckStartLayoutDefinitionCases();
        var state = CreateStartLayoutSmokeState();
        await RunStartLayoutMutationCasesAsync(state);
        await RunStartLayoutFaultCasesAsync(state);
    }
}
