using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{
    private static async Task<bool> RollbackBatchAsync(IEnumerable<RollbackIntent> items,
        RegistryAtomicSnapshot atomicSnapshot, List<string> errors)
    {
        bool restored = true;
        foreach (var item in items.Reverse())
        {
            try
            {
                if (!await RollbackSingleItemPhaseAsync(item, atomicSnapshot, errors).ConfigureAwait(false))
                    restored = false;
            }
            catch (Exception ex)
            {
                restored = false;
                string failure = item.Tweak.Name + ": rollback selhal — " + ex.Message;
                errors.Add(failure);
                item.Tweak.LastError = failure;
                item.Tweak.ExecutionState = IsElevationException(ex)
                    ? TweakExecutionState.RequiresElevation
                    : TweakExecutionState.Failed;
                item.Tweak.Status = "Rollback selhal • ověřuji skutečný stav";
                LogService.Error("rollback", "Rollback " + item.Tweak.Id, ex);
                await TrySynchronizeActualStateAsync(
                    item.Tweak, "rollback-failure", item.Expected).ConfigureAwait(false);
            }
        }
        return restored;
    }

    private static async Task<(bool Verified, bool Actual)> VerifyWithRetryAsync(IOptimizerModule module, bool initialActual, bool expected, CancellationToken token)
    {
        bool actual = initialActual;
        // Most registry/API changes settle instantly. The final retry only runs on the
        // failure path and avoids false negatives from delayed Windows state propagation.
        int[] fallbackDelays = [0, 220, 650, 1450];
        for (int attempt = 0; attempt < fallbackDelays.Length; attempt++)
        {
            int delay = RustNativeCore.TryTweakCoreVerifyRetryDelayMs(attempt, out int nativeDelay)
                ? nativeDelay
                : fallbackDelays[attempt];
            if (delay > 0) await Task.Delay(delay, token);
            actual = await module.VerifyAsync(token);
            if (actual == expected) return (true, actual);
        }
        return (false, actual);
    }

    private static async Task TrySynchronizeRestoreStateAsync(
        TweakDefinition tweak, bool previousSelection, string reason)
    {
        // Cancellation can arrive after a privileged worker performed the
        // native write. Use a fresh, bounded read-only verification. Never
        // turn a failed readback into a claim that original state was restored.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            bool actual = await OptimizerModuleRuntime.From(tweak)
                .VerifyAsync(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
            bool userRestaged;
            bool syncPending;
            bool cancelledStatus;
            if (RustNativeCore.TryTweakCoreClassifyRestoreResync(
                tweak.Pending, previousSelection, reason, out int resyncMask))
            {
                userRestaged = (resyncMask & RustNativeCore.TweakCoreRestoreResyncFlagUserRestaged) != 0;
                syncPending = (resyncMask & RustNativeCore.TweakCoreRestoreResyncFlagSyncPending) != 0;
                cancelledStatus = (resyncMask & RustNativeCore.TweakCoreRestoreResyncFlagCancelledStatus) != 0;
            }
            else
            {
                userRestaged = tweak.Pending != previousSelection;
                syncPending = !userRestaged;
                cancelledStatus = reason == "restore-original-cancelled";
            }
            tweak.Current = actual;
            if (syncPending) tweak.Pending = actual;
            tweak.IsLoaded = true;
            tweak.LastVerifiedUtc = DateTime.UtcNow;
            // A successful state read does not erase the original restore
            // failure: the caller still needs the native-write error.
            if (cancelledStatus)
                tweak.Status = "Zrušeno • skutečný stav znovu ověřen";
            LogService.Info("tweaks",
                $"RESTORE_STATE_RESYNC_OK id={tweak.Id} reason={reason} actual={actual} preservedPending={userRestaged}");
        }
        catch (Exception ex)
        {
            InvalidateDetection(tweak, ex);
            LogService.Error("tweaks",
                $"RESTORE_STATE_RESYNC_FAIL id={tweak.Id} reason={reason}", ex);
        }
    }

    private static async Task RefreshActualAfterFailureAsync(TweakDefinition tweak, bool expected, CancellationToken token)
    {
        try
        {
            bool actual = await OptimizerModuleRuntime.From(tweak).VerifyAsync(token);
            tweak.Current = actual;
            // Keep a newer user-staged choice intact. Rollback will only
            // synchronize Pending if it still matches this apply's intent.
            tweak.IsLoaded = true;
        }
        catch (Exception ex)
        {
            tweak.LastError = ex.Message;
            LogService.Error("tweaks", "Refresh actual after failure " + tweak.Id, ex);
        }
    }

    private static async Task TrySynchronizeActualStateAsync(
        TweakDefinition tweak, string reason, bool? expectedSelection = null)
    {
        // A failed rollback must not stall the entire batch indefinitely
        // while reading a hung Windows API or privileged module. Verify only,
        // with an independent budget after the caller's token was cancelled.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            bool actual = await OptimizerModuleRuntime.From(tweak)
                .VerifyAsync(budget.Token).WaitAsync(budget.Token).ConfigureAwait(false);
            tweak.Current = actual;
            bool syncPending = RustNativeCore.TryTweakCoreShouldSyncPendingOnActualResync(
                expectedSelection, tweak.Pending, out bool nativeSyncPending)
                ? nativeSyncPending
                : !expectedSelection.HasValue || tweak.Pending == expectedSelection.Value;
            if (syncPending)
                tweak.Pending = actual;
            tweak.IsLoaded = true;
            tweak.LastVerifiedUtc = DateTime.UtcNow;
            // Read-back is not proof the intended rollback succeeded: the
            // native mutation already failed or was blocked for safety.
            tweak.Status = "Rollback selhal • skutečný stav ověřen";
            LogService.Info("tweaks", $"STATE_RESYNC_OK id={tweak.Id} reason={reason} actual={actual}");
        }
        catch (Exception verifyEx)
        {
            string? rollbackError = tweak.LastError;
            InvalidateDetection(tweak, verifyEx);
            if (!string.IsNullOrEmpty(rollbackError))
                tweak.LastError = rollbackError + "; ověření skutečného stavu selhalo: " + verifyEx.Message;
            tweak.Status = "Rollback selhal • skutečný stav neověřen";
            LogService.Error("tweaks", $"STATE_RESYNC_FAIL id={tweak.Id} reason={reason}", verifyEx);
        }
    }

    private static bool ShouldUseElevatedWorker(TweakDefinition tweak)
    {
        bool isWorker = WorkerExecutionContext.IsWorker;
        bool isAdmin = WorkerPrivilegePolicy.IsAdministrator();
        if (RustNativeCore.TryTweakCoreShouldUseElevatedWorker(
            tweak.RequiresAdmin, isWorker, isAdmin, out bool nativeUseWorker))
            return nativeUseWorker;
        return tweak.RequiresAdmin && !isWorker && !isAdmin;
    }
}
