using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // These fixtures exercise the production transaction only: no registry
    // reads, registry writes, running services or user settings are touched.
    internal static async Task RunFilterKeysShortcutSmokeAsync()
    {
        CheckFilterKeysDefinitionCases();
        var state = CreateFilterKeysSmokeState();
        await RunFilterKeysMutationCasesAsync(state);
        await RunFilterKeysFaultCasesAsync(state);
    }
}
