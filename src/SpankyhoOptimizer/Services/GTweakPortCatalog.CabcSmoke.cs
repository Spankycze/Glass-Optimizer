using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // All operations are fake delegates, never actual Windows registry writes.
    internal static async Task RunCabcMutationSmokeAsync()
    {
        CheckCabcDefinitionCases();
        var state = CreateCabcSmokeState();
        await RunCabcMutationCasesAsync(state);
        await RunCabcFaultCasesAsync(state);
    }
}
