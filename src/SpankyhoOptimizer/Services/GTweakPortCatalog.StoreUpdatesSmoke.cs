using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure fault-injection tests of the production transaction boundary.
    // No actual HKLM policy writes or changes to Microsoft Store settings.
    internal static async Task RunStoreUpdatesMutationSmokeAsync()
    {
        CheckStoreDefinitionCases();
        var state = CreateStoreUpdatesSmokeState();
        await RunStoreMutationCasesAsync(state);
        await RunStoreFaultCasesAsync(state);
    }
}
