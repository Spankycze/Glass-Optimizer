using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // No HKLM access: exercised using fake calls to the exact production transaction.
    internal static async Task RunRealtekIdleMutationSmokeAsync()
    {
        CheckRealtekIdleDefinitionCases();
        var state = CreateRealtekIdleSmokeState();
        await RunRealtekIdleMutationCasesAsync(state);
        await RunRealtekIdleFaultCasesAsync(state);
    }
}
