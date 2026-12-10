using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{
    // Fault-injected production batch; no registry keys or user settings touched.
    internal static async Task RunRestoreAllSmokeAsync()
    {
        var state = CreateRestoreAllSmokeState();
        await RunRestoreAllCasesAsync(state);
        await RunRestoreAllFaultCasesAsync(state);
    }
}
