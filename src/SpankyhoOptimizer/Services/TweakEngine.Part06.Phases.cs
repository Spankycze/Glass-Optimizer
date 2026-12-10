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
        var (verifyHandled, verifyResult, actual, verified) = await ApplyIntentVerifyPhaseAsync(state);
        if (verifyHandled) return verifyResult;
        return await ApplyIntentVerifyFallbackPhaseAsync(state, verified, actual);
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

