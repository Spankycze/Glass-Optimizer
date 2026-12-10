using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakFactory
{
    // No real registry opens/writes, no Windows processes stopped or restarted.
    internal static async Task RunDwordMutationSmokeAsync()
    {
        CheckDwordDefinitionCases();
        var state = CreateDwordSmokeState();
        await RunDwordMutationCasesAsync(state);
        await RunDwordFaultCasesAsync(state);
    }
}
