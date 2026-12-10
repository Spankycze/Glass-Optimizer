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

    private static async Task<(bool Handled, (int IntentFlow, bool AuditStopped, long BackendMs, bool DeferredRestart, long JournalMs, bool RollbackSucceeded, bool RolledBack, long VerifyMs) Result, bool Actual, bool Verified)> ApplyIntentVerifyPhaseAsync(TweakIntentState state)
    {
            state.Token.ThrowIfCancellationRequested();
            // Admin/version/hardware compatibility was already validated atomically by preflight.
            var module = OptimizerModuleRuntime.From(state.Tweak);
            state.Tweak.Status = "Aplikuji…";
            state.PhaseStart = state.TotalSw.ElapsedMilliseconds;
            bool elevatedWorker = ShouldUseElevatedWorker(state.Tweak);
            bool workerActual = state.Tweak.Current;
            if (elevatedWorker)
            {
                var workerResult = await WorkerClientService.RunAsync<TweakWorkerResult>(
                    "state.Tweak-set",
                    WorkerPayloads.Encode(new TweakWorkerRequest(state.Tweak.Id, state.Expected)),
                    TimeSpan.FromMinutes(10),
                    state.Token).ConfigureAwait(false);
                workerActual = workerResult.Actual;
            }
            else
            {
                await module.ApplyAsync(state.Expected, state.Token).ConfigureAwait(false);
            }
            state.BackendMs += state.TotalSw.ElapsedMilliseconds - state.PhaseStart;
            state.Progress?.Report("Verify");
            state.Tweak.Status = "Ověřuji…";
            state.PhaseStart = state.TotalSw.ElapsedMilliseconds;
            var (verified, actual) = elevatedWorker
                ? (workerActual == state.Expected, workerActual)
                : await VerifyWithRetryAsync(module, state.Tweak.Current, state.Expected, state.Token).ConfigureAwait(false);
            state.VerifyMs += state.TotalSw.ElapsedMilliseconds - state.PhaseStart;
            state.Tweak.Current = actual;
            state.Tweak.LastVerifiedUtc = DateTime.UtcNow;
            if (RustNativeCore.TryTweakEngineClassifyVerifyOutcome(
                    verified, state.Tweak.RestartRequired, actual, state.Tweak.Pending == state.Expected,
                    out var verifyTransition))
            {
                state.Tweak.ExecutionState = verifyTransition.ExecutionState switch
                {
                    RustNativeCore.TweakExecStateApplied => TweakExecutionState.Applied,
                    RustNativeCore.TweakExecStateRequiresRestart => TweakExecutionState.RequiresRestart,
                    RustNativeCore.TweakExecStateFailed => TweakExecutionState.Failed,
                    _ => TweakExecutionState.NotApplied
                };
                state.Tweak.Status = verifyTransition.StatusKind switch
                {
                    RustNativeCore.TweakVerifyStatusPendingRestart => "Čeká na restart",
                    RustNativeCore.TweakVerifyStatusUnverified => "Neověřeno",
                    RustNativeCore.TweakVerifyStatusVerifiedRestart => "Ověřeno • restart",
                    _ => "Ověřeno"
                };
                if (verifyTransition.Action == RustNativeCore.TweakVerifyActionRollbackAndBreak)
                {
                    string msg = state.Tweak.Name + ": Windows změnu po aplikaci nepotvrdil.";
                    state.Tweak.LastError = msg;
                    state.Errors.Add(msg);
                    state.RolledBack = true;
                    state.RollbackSucceeded = await RollbackBatchAsync(
                        state.Applied.Append(new RollbackIntent(state.Tweak, state.Previous, state.Expected)),
                        state.AtomicSnapshot, state.Errors).ConfigureAwait(false);
                return (true, (1, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs), actual, verified);
                }
                if (verifyTransition.Action == RustNativeCore.TweakVerifyActionDeferredRestartContinue)
                {
                    state.DeferredRestart = true;
                    state.Errors.Add(state.Tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                    state.Applied.Add(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
                return (true, (2, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs), actual, verified);
                }
                if (verifyTransition.SyncPendingToActual != 0) state.Tweak.Pending = actual;
            }
        return (false, default, actual, verified);
    }

    private static async Task<(int IntentFlow, bool AuditStopped, long BackendMs, bool DeferredRestart, long JournalMs, bool RollbackSucceeded, bool RolledBack, long VerifyMs)> ApplyIntentVerifyFallbackPhaseAsync(TweakIntentState state, bool verified, bool actual)
    {
            if (!verified)
            {
                // Native verification can outlast a newly staged UI choice;
                // leave Pending untouched rather than discarding it.
                state.Tweak.Status = state.Tweak.RestartRequired ? "Čeká na restart" : "Neověřeno";
                state.Tweak.ExecutionState = state.Tweak.RestartRequired
                    ? TweakExecutionState.RequiresRestart
                    : TweakExecutionState.Failed;
                if (!state.Tweak.RestartRequired)
                {
                    string msg = state.Tweak.Name + ": Windows změnu po aplikaci nepotvrdil.";
                    state.Tweak.LastError = msg;
                    state.Errors.Add(msg);
                    state.RolledBack = true;
                    state.RollbackSucceeded = await RollbackBatchAsync(
                        state.Applied.Append(new RollbackIntent(state.Tweak, state.Previous, state.Expected)),
                        state.AtomicSnapshot, state.Errors).ConfigureAwait(false);
                    return (1, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
                }
                state.DeferredRestart = true;
                state.Errors.Add(state.Tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                state.Applied.Add(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
                return (2, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
            }
            if (state.Tweak.Pending == state.Expected) state.Tweak.Pending = actual;
            state.Tweak.Status = state.Tweak.RestartRequired ? "Ověřeno • restart" : "Ověřeno";
            state.Tweak.ExecutionState = state.Tweak.RestartRequired
                ? TweakExecutionState.RequiresRestart
                : actual ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
            state.Applied.Add(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
            LogService.Info("tweaks", $"Applied {state.Tweak.Id}={actual}");
            state.PhaseStart = state.TotalSw.ElapsedMilliseconds;
            try
            {
                await OperationJournalService.WriteAsync(state.Id, "state.Tweak",
                    state.Expected ? "enable" : "disable", state.Tweak.Id,
                    "Verified", state.Tweak.Status, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception auditError)
            {
                // The actual Windows mutation was already verified.
                // Do NOT reach the outer catch/rollback for audit I/O.
                string warning = state.Tweak.Name +
                    ": změna byla ověřena, ale auditní záznam se nepodařilo uložit.";
                state.AuditWarnings.Add(warning);
                state.AuditStopped = true;
                state.Tweak.LastError = warning;
                state.Tweak.Status = "Ověřeno • audit chybí";
                LogService.Error("tweaks", "Apply verified audit " + state.Tweak.Id,
                    auditError);
            }
            state.JournalMs += state.TotalSw.ElapsedMilliseconds - state.PhaseStart;
        return (0, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
    }
}

