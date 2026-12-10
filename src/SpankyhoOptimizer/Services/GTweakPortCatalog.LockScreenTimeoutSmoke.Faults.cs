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

    private static async Task RunLockFaultCasesAsync(LockScreenTimeoutSmokeState state)
    {
        await RunLockFaultCasesPartAAsync(state);
        await RunLockFaultCasesPartBAsync(state);
    }
}

