using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // These cases invoke the SAME production transaction through in-memory
    // callbacks. They never change Windows registry values or local policies.
    internal static async Task RunCeipMutationSmokeAsync()
    {
        CheckCeipDefinitionCases();
        var state = CreateCeipSmokeState();
        await RunCeipMutationCasesAsync(state);
        await RunCeipFaultCasesAsync(state);
    }
}
