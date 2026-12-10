using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Calls production state machine using in-memory delegates only; never
    // opens HKLM and never changes the user's Windows speech settings.
    internal static async Task RunSpeechModelMutationSmokeAsync()
    {
        CheckSpeechDefinitionCases();
        var state = CreateSpeechModelSmokeState();
        await RunSpeechMutationCasesAsync(state);
        await RunSpeechFaultCasesAsync(state);
    }
}
