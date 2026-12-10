using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // No registry or user-setting writes: only delegates are executed.
    internal static async Task RunStringTweakMutationSmokeAsync()
    {
        CheckStringTweakDefinitionCases();
        var state = CreateStringTweakSmokeState();
        await RunStringTweakMutationCasesAsync(state);
        await RunStringTweakFaultCasesAsync(state);
    }
}
