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

    private sealed class TweakIntentState
    {
        internal CancellationToken Token { get; init; }
        internal IProgress<string>? Progress { get; init; }
        internal System.Diagnostics.Stopwatch TotalSw { get; init; } = null!;
        internal List<string> Errors { get; init; } = null!;
        internal List<string> AuditWarnings { get; init; } = null!;
        internal List<RollbackIntent> Applied { get; init; } = null!;
        internal RegistryAtomicSnapshot AtomicSnapshot { get; init; }
        internal WriteAheadTransaction? Transaction { get; init; }
        internal ApplyIntent Intent { get; init; }
        internal bool AuditStopped { get; set; }
        internal long BackendMs { get; set; }
        internal bool DeferredRestart { get; set; }
        internal long JournalMs { get; set; }
        internal bool RollbackSucceeded { get; set; }
        internal bool RolledBack { get; set; }
        internal long VerifyMs { get; set; }
        internal long PhaseStart { get; set; }
        internal TweakDefinition Tweak { get; set; } = null!;
        internal bool Expected { get; set; }
        internal bool Previous { get; set; }
        internal string Id { get; set; } = string.Empty;
    }

    private static async Task<(int IntentFlow, bool AuditStopped, long BackendMs, bool DeferredRestart, long JournalMs, bool RollbackSucceeded, bool RolledBack, long VerifyMs)> ApplyTweakIntentBodyAsync(TweakIntentState state)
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
                    return (1, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
                }
                if (verifyTransition.Action == RustNativeCore.TweakVerifyActionDeferredRestartContinue)
                {
                    state.DeferredRestart = true;
                    state.Errors.Add(state.Tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                    state.Applied.Add(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
                    return (2, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
                }
                if (verifyTransition.SyncPendingToActual != 0) state.Tweak.Pending = actual;
            }
            else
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
            }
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

    private static async Task RollbackCancelledIntentAsync(TweakIntentState state)
    {
            state.Errors.Add(state.Tweak.Name + ": operace byla zrušena, vracím dávku.");
            await RefreshActualAfterFailureAsync(state.Tweak, state.Expected, CancellationToken.None);
            bool includeCurrentOnCancel = RustNativeCore.TryTweakEngineShouldIncludeCurrentInRollback(
                state.Tweak.IsLoaded, state.Tweak.Current, state.Previous, out bool nativeCancelInclude)
                ? nativeCancelInclude
                : !(state.Tweak.IsLoaded && state.Tweak.Current == state.Previous);
            var cancelRollbackTargets = !includeCurrentOnCancel
                ? (IEnumerable<RollbackIntent>)state.Applied
                : state.Applied.Append(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
            if (!includeCurrentOnCancel)
            {
                state.Tweak.Status = state.Tweak.Current ? "Aktivní" : "Výchozí / vypnuto";
                state.Tweak.ExecutionState = state.Tweak.Current ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
            }
            state.RolledBack = true;
            state.RollbackSucceeded = await RollbackBatchAsync(cancelRollbackTargets, state.AtomicSnapshot, state.Errors);
            if (state.Transaction != null)
            {
                try
                {
                    await WriteAheadTransactionService.MarkAsync(state.Transaction,
                        state.RollbackSucceeded ? "RolledBack" : "RollbackFailed",
                        "Apply cancelled").ConfigureAwait(false);
                }
                catch (Exception journalError)
                {
                    // Preserve the original user cancellation. An audit
                    // failure is logged but must not hide a partial native
                    // rollback or replace OperationCanceledException.
                    LogService.Error("tweaks",
                        "Cancelled apply state.Transaction journal " + state.Tweak.Id,
                        journalError);
                }
            }
    }

    private static async Task<(int IntentFlow, bool AuditStopped, long BackendMs, bool DeferredRestart, long JournalMs, bool RollbackSucceeded, bool RolledBack, long VerifyMs)> ApplyIntentFailureAsync(TweakIntentState state, Exception ex)
    {
            bool requiresElevation = IsElevationException(ex);
            state.Tweak.LastError = ex.Message;
            state.Tweak.ExecutionState = requiresElevation
                ? TweakExecutionState.RequiresElevation
                : TweakExecutionState.Failed;
            state.Tweak.Status = requiresElevation
                ? "Vyžaduje oprávnění správce • " + state.Id
                : "Selhalo • " + state.Id;
            state.Errors.Add(state.Tweak.Name + ": " + ex.Message + " [" + state.Id + "]");
            LogService.Error("tweaks", "Apply " + state.Tweak.Id + " state.Id=" + state.Id, ex);
            try { await OperationJournalService.WriteAsync(state.Id, "state.Tweak", state.Expected ? "enable" : "disable", state.Tweak.Id, requiresElevation ? "RequiresElevation" : "Failed", ex.Message, CancellationToken.None); } catch { }
            await RefreshActualAfterFailureAsync(state.Tweak, state.Expected, state.Token);
            bool includeCurrentOnFail = RustNativeCore.TryTweakEngineShouldIncludeCurrentInRollback(
                state.Tweak.IsLoaded, state.Tweak.Current, state.Previous, out bool nativeFailInclude)
                ? nativeFailInclude
                : !(state.Tweak.IsLoaded && state.Tweak.Current == state.Previous);
            var failRollbackTargets = !includeCurrentOnFail
                ? (IEnumerable<RollbackIntent>)state.Applied
                : state.Applied.Append(new RollbackIntent(state.Tweak, state.Previous, state.Expected));
            state.RolledBack = true;
            state.RollbackSucceeded = await RollbackBatchAsync(failRollbackTargets, state.AtomicSnapshot, state.Errors);
            return (1, state.AuditStopped, state.BackendMs, state.DeferredRestart, state.JournalMs, state.RollbackSucceeded, state.RolledBack, state.VerifyMs);
    }
}

