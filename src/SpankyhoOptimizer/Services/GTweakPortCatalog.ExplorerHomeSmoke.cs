using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Tests the exact production delegate-based mutation path without
    // Windows registry, file-receipt, Explorer or user-settings operations.
    internal static async Task RunExplorerHomeMutationSmokeAsync()
    {
        CheckExplorerHomeDefinitionCases();
        var state = CreateExplorerHomeSmokeState();
        await RunExplorerHomeMutationCasesAsync(state);
        await RunExplorerHomeFaultCasesAsync(state);
    }
}
