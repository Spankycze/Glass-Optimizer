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

    private static async Task RestoreIntentsLoopAsync(
        RestoreIntent[] intents, List<string> errors, CancellationToken token)
    {
        bool auditFailed = false;
        bool restoreFailed = false;
        foreach (RestoreIntent intent in intents)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition tweak = intent.Tweak;
            if (!RestoreIntentStillCurrent(intent))
            {
                errors.Add(tweak.Name +
                    ": stav nebo výběr se během čekání změnil, obnova nebyla provedena.");
                break;
            }
            var module = OptimizerModuleRuntime.From(tweak);
            if (!module.CanRestoreOriginal)
            {
                errors.Add(tweak.Name + ": explicitní original-value revert není dostupný.");
                break;
            }

            tweak.IsBusy = true;
            string correlationId = ErrorService.NewCorrelationId();
            using var scope = LogService.BeginScope("tweak-revert:" + tweak.Id, correlationId);
            try
            {
                tweak.Status = "Vracím původní hodnotu…";
                // A loaded UI row can drift while waiting for the coordinator.
                // Fail closed if Windows changed externally, even if the
                // in-memory choice still matches the originally queued intent.
                // AI-owned restored definitions without prior UI detection
                // keep their separate exact-signature ownership checks.
                if (intent.IsLoaded)
                {
                    bool before = await module.VerifyAsync(token).ConfigureAwait(false);
                    bool driftDetected = RustNativeCore.TryTweakEngineRestoreDriftDetected(
                        intent.IsLoaded, before, tweak.Current, intent.Current, tweak.Pending, intent.Pending,
                        out bool nativeDrift)
                        ? nativeDrift
                        : before != intent.Current ||
                          tweak.Current != intent.Current ||
                          tweak.Pending != intent.Pending;
                    if (driftDetected)
                        throw new InvalidOperationException(
                            "Skutečný stav Windows nebo výběr se změnil, obnova byla zablokována.");
                }
                bool actual;
                if (ShouldUseElevatedWorker(tweak))
                {
                    var workerResult = await WorkerClientService.RunAsync<TweakWorkerResult>(
                        "tweak-restore",
                        WorkerPayloads.Encode(new TweakWorkerRequest(tweak.Id, tweak.Current)),
                        TimeSpan.FromMinutes(10),
                        token).ConfigureAwait(false);
                    actual = workerResult.Actual;
                }
                else
                {
                    await module.RestoreOriginalAsync(token).ConfigureAwait(false);
                    actual = await module.VerifyAsync(token).ConfigureAwait(false);
                }
                // Do not erase a Pending choice made in the UI while the
                // native restoration was in flight.
                bool userRestaged;
                TweakExecutionState restoredExecState;
                if (RustNativeCore.TryTweakEngineClassifyRestorePostState(
                        tweak.RestartRequired, actual, tweak.Pending, intent.Pending,
                        out int execStateCode, out bool nativeRestaged))
                {
                    userRestaged = nativeRestaged;
                    restoredExecState = execStateCode switch
                    {
                        RustNativeCore.TweakExecStateApplied => TweakExecutionState.Applied,
                        RustNativeCore.TweakExecStateRequiresRestart => TweakExecutionState.RequiresRestart,
                        _ => TweakExecutionState.NotApplied
                    };
                }
                else
                {
                    userRestaged = tweak.Pending != intent.Pending;
                    restoredExecState = tweak.RestartRequired
                        ? TweakExecutionState.RequiresRestart
                        : actual ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
                }
                tweak.Current = actual;
                if (!userRestaged) tweak.Pending = actual;
                tweak.LastVerifiedUtc = DateTime.UtcNow;
                tweak.LastError = null;
                tweak.IsLoaded = true;
                tweak.ExecutionState = restoredExecState;
                tweak.Status = userRestaged
                    ? "Původní hodnota obnovena • nový výběr zachován"
                    : "Původní hodnota obnovena";
                // A failed audit file write must not turn a verified native
                // original-value restoration into a fictitious restore error.
                try
                {
                    await OperationJournalService.WriteAsync(
                        correlationId,
                        "tweak-revert-original",
                        "restore-original",
                        tweak.Id,
                        "Verified",
                        tweak.Status,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception auditError)
                {
                    string auditMessage = tweak.Name +
                        ": původní hodnota obnovena, ale auditní záznam nelze uložit.";
                    errors.Add(auditMessage);
                    tweak.LastError = auditMessage;
                    auditFailed = true;
                    LogService.Error("tweaks",
                        "Restore original audit " + tweak.Id, auditError);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The worker/native write may have completed before the
                // cancellation arrived. Read the real state without the
                // cancelled token; preserve any newer user's Pending choice.
                await TrySynchronizeRestoreStateAsync(
                    tweak, intent.Pending, "restore-original-cancelled").ConfigureAwait(false);
                throw;
            }
            catch (Exception ex)
            {
                // A failed native restore or its uncertain read-back must not
                // be followed by additional destructive restores in this batch.
                restoreFailed = true;
                bool requiresElevation = IsElevationException(ex);
                tweak.LastError = ex.Message;
                tweak.ExecutionState = requiresElevation
                    ? TweakExecutionState.RequiresElevation
                    : TweakExecutionState.Failed;
                tweak.Status = (requiresElevation ? "Vyžaduje oprávnění správce • " : "Obnova selhala • ") + correlationId;
                errors.Add(tweak.Name + ": " + ex.Message + " [" + correlationId + "]");
                LogService.Error("tweaks", "Restore original " + tweak.Id + " id=" + correlationId, ex);
                await TrySynchronizeRestoreStateAsync(
                    tweak, intent.Pending, "restore-original-failure").ConfigureAwait(false);
                try
                {
                    await OperationJournalService.WriteAsync(
                        correlationId,
                        "tweak-revert-original",
                        "restore-original",
                        tweak.Id,
                        requiresElevation ? "RequiresElevation" : "Failed",
                        ex.Message,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch { }
            }
            finally
            {
                tweak.IsBusy = false;
            }
            // Stop after any failed/uncertain restore or missing audit, rather
            // than applying the rest of the batch to an inconsistent system.
            if (auditFailed || restoreFailed) break;
        }
    }
}

