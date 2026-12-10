using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    private static async Task<int> DisableStartupMatchesAsyncPhase(string key, CancellationToken token, Def def, List<StartupEntry> matches, IReadOnlyList<StartupEntry> live)
    {
        if (!HasExactFreshStartupBatch(def, matches, live))
            throw new InvalidOperationException(
                "Startup položky se mezitím změnily. Obnov seznam a akci znovu potvrď.");

        int changed = 0;
        try
        {
            foreach (var item in matches)
            {
                token.ThrowIfCancellationRequested();
                await StartupManagerService.SetEnabledAsync(item, false, token).ConfigureAwait(false);
                changed++;
            }
        }
        finally
        {
            // A cancelled or failed batch can still have disabled earlier entries.
            if (changed > 0)
                StartupManagerService.InvalidateCache(invalidateTaskScheduler: false);
        }
        LogService.Info("startup", $"BACKGROUND_STARTUP_DISABLED key={key} count={changed}");
        return changed;
    }
}
