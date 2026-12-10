using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{

    internal static async Task ExecuteRestorePlanAsyncPhase(
        StorageRestorePlan plan,
        Func<bool, CancellationToken, Task> restoreScheduled,
        Func<int, CancellationToken, Task> restoreLastAccess,
        Func<int, CancellationToken, Task> restoreTrim,
        Func<CancellationToken, Task<StorageOptimizationSnapshot>> readback,
        CancellationToken token)
    {
        // Continue independent restore attempts if one command fails; never
        // report success before an uncached read-back of attempted fields.
        var errors = new List<Exception>(4);
        async Task AttemptAsync(string label, Func<Task> restore)
        {
            try { await restore().ConfigureAwait(false); }
            catch (Exception ex)
            {
                errors.Add(new InvalidOperationException(label + " rollback selhal.", ex));
            }
        }

        if (plan.ScheduledOptimize is bool enabled)
            await AttemptAsync("Scheduled Optimize", () =>
                restoreScheduled(enabled, token)).ConfigureAwait(false);
        if (plan.LastAccessMode is int lastMode)
            await AttemptAsync("NTFS Last Access", () =>
                restoreLastAccess(lastMode, token)).ConfigureAwait(false);
        if (plan.TrimDisableDeleteNotify is int trimValue)
            await AttemptAsync("NTFS TRIM", () =>
                restoreTrim(trimValue, token)).ConfigureAwait(false);

        // Force a fresh readback, never a possibly stale two-second snapshot.
        try
        {
            var restored = await readback(token).ConfigureAwait(false);
            if (plan.ScheduledOptimize.HasValue &&
                restored.ScheduledOptimizeEnabled != plan.ScheduledOptimize)
                errors.Add(new InvalidOperationException("Scheduled Optimize rollback read-back mismatch."));
            if (plan.LastAccessMode.HasValue && restored.LastAccessMode != plan.LastAccessMode)
                errors.Add(new InvalidOperationException("Last Access rollback read-back mismatch."));
            if (plan.TrimDisableDeleteNotify.HasValue &&
                restored.TrimEnabled != (plan.TrimDisableDeleteNotify.Value == 0))
                errors.Add(new InvalidOperationException("TRIM rollback read-back mismatch."));
        }
        catch (Exception ex)
        {
            errors.Add(new InvalidOperationException("Storage rollback read-back failed.", ex));
        }

        if (errors.Count != 0)
            throw new AggregateException("Původní stav úložiště nebyl plně obnoven a ověřen.", errors);
    }
}

