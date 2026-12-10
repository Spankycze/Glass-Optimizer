using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // This tests production delegates with fakes; no registry keys or Windows
    // pointer settings are read or modified.
    internal static async Task RunPointerPrecisionMutationSmokeAsync()
    {
        CheckPointerPrecisionDefinitionCases();
        var state = CreatePointerPrecisionSmokeState();
        await RunPointerPrecisionMutationCasesAsync(state);
        await RunPointerPrecisionFaultCasesAsync(state);
    }
}
