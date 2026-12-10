using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // No Windows registry, filesystem receipt or Explorer operations occur.
    // Transaction delegates are the same ones used in production.
    internal static async Task RunThisPcFolderMutationSmokeAsync()
    {
        CheckThisPcDefinitionCases();
        var state = CreateThisPcFoldersSmokeState();
        await RunThisPcMutationCasesAsync(state);
        await RunThisPcFaultCasesAsync(state);
    }
}
