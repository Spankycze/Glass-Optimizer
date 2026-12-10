using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // All mutation callbacks use in-memory state. No real HKLM keys,
    // original-state files or Windows components are changed by these tests.
    internal static async Task RunPcHealthMutationSmokeAsync()
    {
        CheckPcHealthDefinitionCases();
        var state = CreatePcHealthSmokeState();
        await RunPcHealthMutationCasesAsync(state);
        await RunPcHealthFaultCasesAsync(state);
    }
}
