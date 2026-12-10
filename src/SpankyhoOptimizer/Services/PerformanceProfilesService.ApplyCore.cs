using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    private static async Task<string> ApplyPerformancePowerProfileCoreAsync(IProgress<PowerProfileProgress>? progress, CancellationToken ct)
    {
        var state = CreateApplyCoreState(progress);
        try
        {
            return await ApplyPerformanceCoreBodyAsync(state, ct);
        }
        catch
        {
            await RollbackPerformanceCoreAsync(state, ct);
            throw;
        }
        finally
        {
            // The rollback path switches the active scheme back and deletes
            // the created plan, then throws without ever reaching the
            // success invalidation; every exit must stop vouching for
            // cached power readings.
            PowerPlanStateService.InvalidateCache();
        }
    }
}

