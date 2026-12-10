using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // Tests the production transaction callbacks without any HKCU writes,
    // registry reads, real wallpaper changes or Explorer restarts.
    internal static async Task RunWallpaperQualityMutationSmokeAsync()
    {
        CheckWallpaperDefinitionCases();
        var state = CreateWallpaperSmokeState();
        await RunWallpaperMutationCasesAsync(state);
        await RunWallpaperFaultCasesAsync(state);
    }
}
