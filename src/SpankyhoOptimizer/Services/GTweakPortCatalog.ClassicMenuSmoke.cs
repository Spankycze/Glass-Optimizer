using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure production-delegate tests: no registry reads/writes, backup file I/O,
    // process restarts, or Windows settings modifications.
    internal static async Task RunClassicMenuMutationSmokeAsync()
    {
        CheckClassicMenuDefinitionCases();
        var state = CreateClassicMenuSmokeState();
        await RunClassicMenuMutationCasesAsync(state);
        await RunClassicMenuFaultCasesAsync(state);
    }
}
