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

    private static async Task<bool> RollbackSingleItemPhaseAsync(RollbackIntent item, RegistryAtomicSnapshot atomicSnapshot, List<string> errors)
    {
                item.Tweak.Status = "Vracím změnu…";
                // The atomic snapshot only restores a value if it still
                // matches this batch's exact native write. A registry drift
                // throws and MUST NOT fall through to an unconditional worker
                // or module rollback that would overwrite the foreign value.
                bool restoredRaw = atomicSnapshot.TryRestore(item.Tweak, item.Expected);
                bool actual;
                if (!restoredRaw && ShouldUseElevatedWorker(item.Tweak))
                {
                    var workerResult = await WorkerClientService.RunAsync<TweakWorkerResult>(
                        "tweak-set",
                        WorkerPayloads.Encode(new TweakWorkerRequest(item.Tweak.Id, item.Previous)),
                        TimeSpan.FromMinutes(10),
                        CancellationToken.None).ConfigureAwait(false);
                    actual = workerResult.Actual;
                }
                else
                {
                    var module = OptimizerModuleRuntime.From(item.Tweak);
                    if (!restoredRaw)
                        await module.RollbackAsync(item.Previous, CancellationToken.None).ConfigureAwait(false);
                    actual = await module.VerifyAsync(CancellationToken.None).ConfigureAwait(false);
                }
                item.Tweak.Current = actual;
                // A user may have restaged this row during the async native
                // write or rollback. Reconcile Current without erasing Pending.
                bool matchedPrevious;
                bool syncPending;
                TweakExecutionState rollbackExecState;
                if (RustNativeCore.TryTweakCoreClassifyRollbackOutcome(
                    actual, item.Previous, item.Tweak.Pending, item.Expected,
                    out int nativeExecState, out int rollbackFlags))
                {
                    matchedPrevious = (rollbackFlags & RustNativeCore.TweakCoreRollbackFlagMatchedPrevious) != 0;
                    syncPending = (rollbackFlags & RustNativeCore.TweakCoreRollbackFlagSyncPending) != 0;
                    rollbackExecState = (TweakExecutionState)nativeExecState;
                }
                else
                {
                    matchedPrevious = actual == item.Previous;
                    syncPending = item.Tweak.Pending == item.Expected;
                    rollbackExecState = matchedPrevious
                        ? (actual ? TweakExecutionState.Applied : TweakExecutionState.NotApplied)
                        : TweakExecutionState.Failed;
                }
                if (syncPending)
                    item.Tweak.Pending = actual;
                item.Tweak.IsLoaded = true;
                item.Tweak.LastVerifiedUtc = DateTime.UtcNow;
                item.Tweak.Status = matchedPrevious ? "Vráceno po chybě" : "Rollback neověřen";
                item.Tweak.ExecutionState = rollbackExecState;
                if (!matchedPrevious)
                {
                    string mismatch = item.Tweak.Name + ": rollback neobnovil předchozí stav.";
                    item.Tweak.LastError = mismatch;
                    errors.Add(mismatch);
                }
                // Journal I/O is not the native restoration. If it fails
                // after successful read-back, preserve the actual rollback
                // outcome and report audit loss separately.
                try
                {
                    await OperationJournalService.WriteAsync(
                        ErrorService.NewCorrelationId(), "rollback",
                        item.Previous ? "enable" : "disable", item.Tweak.Id,
                        actual == item.Previous ? "Verified" : "Mismatch",
                        item.Tweak.Status, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception auditError)
                {
                    string auditMessage = item.Tweak.Name +
                        ": stav rollbacku ověřen, ale auditní záznam se nepodařilo uložit.";
                    errors.Add(auditMessage);
                    item.Tweak.LastError = auditMessage;
                    LogService.Error("rollback", "Rollback audit " + item.Tweak.Id, auditError);
                }
        return matchedPrevious;
    }
}

