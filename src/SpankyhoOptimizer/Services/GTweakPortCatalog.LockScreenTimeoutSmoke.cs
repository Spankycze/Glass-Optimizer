using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    // These scenarios use the production transaction with only fake callbacks.
    // There are no HKLM writes and no changes to Windows power settings.
    internal static async Task RunLockScreenTimeoutMutationSmokeAsync()
    {
        CheckLockScreenDefinitionCase();
        var state = CreateLockScreenTimeoutSmokeState();
        await RunLockMutationCasesAsync(state);
        await RunLockFaultCasesAsync(state);
    }
}
