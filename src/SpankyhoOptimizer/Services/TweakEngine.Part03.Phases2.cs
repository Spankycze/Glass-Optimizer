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

    private static async Task TrySynchronizeRestoreStateAsyncPhase(TweakDefinition tweak, bool previousSelection, string reason, System.Threading.CancellationTokenSource timeout)
    {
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
}
