using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Exactly the production transaction; injected delegates never touch Windows.
    internal static async Task RunRotatingLockScreenMutationSmokeAsync()
    {
        CheckRotatingLockScreenDefinitionCases();
        var state = CreateRotatingLockScreenSmokeState();
        await RunRotatingLockScreenMutationCasesAsync(state);
        await RunRotatingLockScreenFaultCasesAsync(state);
    }
}
