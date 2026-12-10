using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Tests call the production service-start state machine with in-memory
    // fake SCM and receipt operations: Windows services are never modified.
    internal static async Task RunServiceStartMutationSmokeAsync()
    {
        CheckServiceStartDefinitionCases();
        var state = CreateServiceStartSmokeState();
        await RunServiceStartMutationCasesAsync(state);
        await RunServiceStartFaultCasesAsync(state);
    }
}
