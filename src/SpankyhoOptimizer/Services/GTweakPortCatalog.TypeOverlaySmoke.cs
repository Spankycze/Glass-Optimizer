using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Pure fault-injection test; no real registry reads, writes, or backup mutations.
    internal static async Task RunTypeOverlayMutationSmokeAsync()
    {
        CheckTypeOverlayDefinitionCases();
        var state = CreateTypeOverlaySmokeState();
        await RunTypeOverlayMutationCasesAsync(state);
        await RunTypeOverlayFaultCasesAsync(state);
    }
}
