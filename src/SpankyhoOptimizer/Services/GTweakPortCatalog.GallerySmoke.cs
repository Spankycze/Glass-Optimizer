using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Production transaction and helpers tested with fake registry delegates.
    // No actual HKLM reads/writes, Explorer restarts or receipt files used.
    internal static async Task RunGalleryMutationSmokeAsync()
    {
        CheckGalleryDefinitionCases();
        var state = CreateGallerySmokeState();
        await RunGalleryMutationCasesAsync(state);
        await RunGalleryFaultCasesAsync(state);
    }
}
