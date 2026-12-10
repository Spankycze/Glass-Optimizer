using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{

    public static async Task<StorageOptimizationSnapshot> ApplyRecommendedAsyncPhase(CancellationToken token, StorageOptimizationSnapshot before, bool trimChanged, bool lastChanged, bool taskChanged, int? targetLastAccessMode)
    {
        try
        {
            if (before.TrimEnabled == false)
            {
                // Mark the write attempt BEFORE awaiting the external tool:
                // it can modify Windows but return an error or be cancelled.
                trimChanged = true;
                await RequireFsutilAsync("behavior set DisableDeleteNotify 0", token).ConfigureAwait(false);
            }

            if (targetLastAccessMode.HasValue)
            {
                // Keep user-managed (0 -> 1) or system-managed (2 -> 3)
                // ownership; do not silently force a system policy to manual.
                lastChanged = true;
                await RequireFsutilAsync(
                    $"behavior set disablelastaccess {targetLastAccessMode.Value}", token)
                    .ConfigureAwait(false);
            }

            if (before.ScheduledOptimizeEnabled == false)
            {
                taskChanged = true;
                await new TaskSchedulerService().SetEnabledAsync(ScheduledDefrag, true, token).ConfigureAwait(false);
            }

            var after = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (before.TrimEnabled == false && after.TrimEnabled != true)
                throw new InvalidOperationException("TRIM read-back nepotvrdil Enabled.");
            if (targetLastAccessMode.HasValue && after.LastAccessMode != targetLastAccessMode)
                throw new InvalidOperationException("Last Access read-back nepotvrdil požadovaný režim správy.");
            if (before.ScheduledOptimizeEnabled == false && after.ScheduledOptimizeEnabled != true)
                throw new InvalidOperationException("Scheduled Optimize read-back nepotvrdil Enabled.");

            LogService.Info("storage",
                $"STORAGE_RECOMMENDED_OK trim={after.TrimEnabled} lastAccess={after.LastAccessMode} scheduled={after.ScheduledOptimizeEnabled}");
            return after;
        }
        catch (Exception applyError)
        {
            try
            {
                await RestoreAttemptedChangesAsync(before, trimChanged, lastChanged, taskChanged)
                    .ConfigureAwait(false);
                LogService.Info("storage", "STORAGE_RECOMMENDED_ROLLBACK_VERIFIED");
            }
            catch (Exception rollbackError)
            {
                LogService.Error("storage", "Storage Recommended rollback failed or read-back mismatched", rollbackError);
                throw new AggregateException(
                    "Storage Recommended selhal a původní nastavení se nepodařilo bezpečně ověřit.",
                    applyError, rollbackError);
            }
            throw;
        }
    }
}
