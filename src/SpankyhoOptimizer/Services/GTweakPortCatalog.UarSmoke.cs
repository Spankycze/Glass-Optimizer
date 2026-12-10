using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure tests of the same transaction invoked by the real UAR toggle:
    // no Windows registry, Explorer, service or persisted receipt changes.
    internal static async Task RunUarMutationSmokeAsync()
    {
        CheckUarDefinitionCases();
        var state = CreateUarSmokeState();
        await RunUarMutationCasesAsync(state);
        await RunUarFaultCasesAsync(state);
    }
}
