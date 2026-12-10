using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Production transaction and restoration callbacks only. No changes to
    // the real registry, receipt files or running Explorer processes.
    internal static async Task RunOneDriveNavMutationSmokeAsync()
    {
        CheckOneDriveDefinitionCases();
        var state = CreateOneDriveNavSmokeState();
        await RunOneDriveMutationCasesAsync(state);
        await RunOneDriveFaultCasesAsync(state);
    }
}
