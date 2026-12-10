using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{

    public static async Task<StorageOptimizationSnapshot> RepairSafeSsdDefaultsAsyncPhase(bool enableNtfsTrim, bool enableScheduledOptimization, CancellationToken token, StorageOptimizationSnapshot before, bool trimChanged, bool taskChanged)
    {
        try
        {
            if (enableNtfsTrim && before.TrimEnabled == false)
            {
                trimChanged = true;
                await RequireFsutilAsync("behavior set DisableDeleteNotify 0", token).ConfigureAwait(false);
            }
            if (enableScheduledOptimization && before.ScheduledOptimizeEnabled == false)
            {
                taskChanged = true;
                await new TaskSchedulerService().SetEnabledAsync(
                    ScheduledDefrag, true, token).ConfigureAwait(false);
            }
            var after = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (trimChanged && after.TrimEnabled != true)
                throw new InvalidOperationException("SSD NTFS TRIM read-back failed.");
            if (taskChanged && after.ScheduledOptimizeEnabled != true)
                throw new InvalidOperationException("SSD Scheduled Optimize read-back failed.");
            return after;
        }
        catch (Exception applyError)
        {
            try
            {
                await RestoreAttemptedChangesAsync(before, trimChanged, false, taskChanged)
                    .ConfigureAwait(false);
                LogService.Info("storage", "SSD_AI_ROLLBACK_VERIFIED");
            }
            catch (Exception rollbackError)
            {
                LogService.Error("storage", "SSD automatic maintenance rollback failed", rollbackError);
                throw new AggregateException(
                    "Automatická údržba SSD selhala a původní nastavení nebylo ověřeno.",
                    applyError, rollbackError);
            }
            throw;
        }
    }
}
