using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // All production delegates are replaced with in-memory actions.
    // No Windows registry, security setting or original-state receipt is touched.
    internal static async Task RunExeWarningsMutationSmokeAsync()
    {
        CheckExeWarningsDefinitionCases();
        var state = CreateExeWarningsSmokeState();
        await RunExeWarningsMutationCasesAsync(state);
        await RunExeWarningsFaultCasesAsync(state);
    }
}
