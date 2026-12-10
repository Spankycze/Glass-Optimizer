using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // All assertions exercise the production transaction with injected fakes.
    // These tests never read/write HKCU or modify shell appearance.
    internal static async Task RunMultiStringMutationSmokeAsync()
    {
        CheckMultiStringDefinitionCase();
        var state = CreateMultiStringSmokeState();
        await RunMultiStringMutationCasesAsync(state);
        await RunMultiStringFaultCasesAsync(state);
    }
}
