using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure-delegate test of the production operation; no Windows registry writes.
    internal static async Task RunLocationExtrasMutationSmokeAsync()
    {
        CheckLocationExtrasDefinitionCases();
        var state = CreateLocationExtrasSmokeState();
        await RunLocationExtrasMutationCasesAsync(state);
        await RunLocationExtrasFaultCasesAsync(state);
    }
}
