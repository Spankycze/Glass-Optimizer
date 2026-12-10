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

    private static async Task<(int IntentFlow, bool AuditStopped, long BackendMs, bool DeferredRestart, long JournalMs, bool RollbackSucceeded, bool RolledBack, long VerifyMs)> ApplyTweakIntentAsync(CancellationToken token, IProgress<string>? progress, System.Diagnostics.Stopwatch totalSw, List<string> errors, List<string> auditWarnings, List<RollbackIntent> applied, RegistryAtomicSnapshot atomicSnapshot, WriteAheadTransaction? transaction, ApplyIntent intent, bool auditStopped, long backendMs, bool deferredRestart, long journalMs, bool rollbackSucceeded, bool rolledBack, long verifyMs)
    {
        long phaseStart = totalSw.ElapsedMilliseconds;
        TweakDefinition tweak = intent.Tweak;
        if (!IntentStillCurrent(intent))
        {
            // A prior item, user interaction or a separate native writer
            // changed this still-unapplied target. Never write a stale
            // target. Roll back only the changes this batch already owns.
            errors.Add(tweak.Name +
                ": výchozí nebo požadovaná hodnota se mezitím změnila; dávka byla zastavena.");
            if (applied.Count != 0)
            {
                rolledBack = true;
                rollbackSucceeded = await RollbackBatchAsync(
                    applied, atomicSnapshot, errors).ConfigureAwait(false);
            }
            return (1, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
        }
        bool expected = intent.Expected;
        bool previous = intent.Previous;
        tweak.IsBusy = true;
        tweak.LastError = null;
        string id = ErrorService.NewCorrelationId();
        using var scope = LogService.BeginScope("tweak:" + tweak.Id, id);
        try
        {
            token.ThrowIfCancellationRequested();
            // Admin/version/hardware compatibility was already validated atomically by preflight.
            var module = OptimizerModuleRuntime.From(tweak);
            tweak.Status = "Aplikuji…";
            phaseStart = totalSw.ElapsedMilliseconds;
            bool elevatedWorker = ShouldUseElevatedWorker(tweak);
            bool workerActual = tweak.Current;
            if (elevatedWorker)
            {
                var workerResult = await WorkerClientService.RunAsync<TweakWorkerResult>(
                    "tweak-set",
                    WorkerPayloads.Encode(new TweakWorkerRequest(tweak.Id, expected)),
                    TimeSpan.FromMinutes(10),
                    token).ConfigureAwait(false);
                workerActual = workerResult.Actual;
            }
            else
            {
                await module.ApplyAsync(expected, token).ConfigureAwait(false);
            }
            backendMs += totalSw.ElapsedMilliseconds - phaseStart;
            progress?.Report("Verify");
            tweak.Status = "Ověřuji…";
            phaseStart = totalSw.ElapsedMilliseconds;
            var (verified, actual) = elevatedWorker
                ? (workerActual == expected, workerActual)
                : await VerifyWithRetryAsync(module, tweak.Current, expected, token).ConfigureAwait(false);
            verifyMs += totalSw.ElapsedMilliseconds - phaseStart;
            tweak.Current = actual;
            tweak.LastVerifiedUtc = DateTime.UtcNow;
            if (RustNativeCore.TryTweakEngineClassifyVerifyOutcome(
                    verified, tweak.RestartRequired, actual, tweak.Pending == expected,
                    out var verifyTransition))
            {
                tweak.ExecutionState = verifyTransition.ExecutionState switch
                {
                    RustNativeCore.TweakExecStateApplied => TweakExecutionState.Applied,
                    RustNativeCore.TweakExecStateRequiresRestart => TweakExecutionState.RequiresRestart,
                    RustNativeCore.TweakExecStateFailed => TweakExecutionState.Failed,
                    _ => TweakExecutionState.NotApplied
                };
                tweak.Status = verifyTransition.StatusKind switch
                {
                    RustNativeCore.TweakVerifyStatusPendingRestart => "Čeká na restart",
                    RustNativeCore.TweakVerifyStatusUnverified => "Neověřeno",
                    RustNativeCore.TweakVerifyStatusVerifiedRestart => "Ověřeno • restart",
                    _ => "Ověřeno"
                };
                if (verifyTransition.Action == RustNativeCore.TweakVerifyActionRollbackAndBreak)
                {
                    string msg = tweak.Name + ": Windows změnu po aplikaci nepotvrdil.";
                    tweak.LastError = msg;
                    errors.Add(msg);
                    rolledBack = true;
                    rollbackSucceeded = await RollbackBatchAsync(
                        applied.Append(new RollbackIntent(tweak, previous, expected)),
                        atomicSnapshot, errors).ConfigureAwait(false);
                    return (1, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
                }
                if (verifyTransition.Action == RustNativeCore.TweakVerifyActionDeferredRestartContinue)
                {
                    deferredRestart = true;
                    errors.Add(tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                    applied.Add(new RollbackIntent(tweak, previous, expected));
                    return (2, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
                }
                if (verifyTransition.SyncPendingToActual != 0) tweak.Pending = actual;
            }
            else
            {
                if (!verified)
                {
                    // Native verification can outlast a newly staged UI choice;
                    // leave Pending untouched rather than discarding it.
                    tweak.Status = tweak.RestartRequired ? "Čeká na restart" : "Neověřeno";
                    tweak.ExecutionState = tweak.RestartRequired
                        ? TweakExecutionState.RequiresRestart
                        : TweakExecutionState.Failed;
                    if (!tweak.RestartRequired)
                    {
                        string msg = tweak.Name + ": Windows změnu po aplikaci nepotvrdil.";
                        tweak.LastError = msg;
                        errors.Add(msg);
                        rolledBack = true;
                        rollbackSucceeded = await RollbackBatchAsync(
                            applied.Append(new RollbackIntent(tweak, previous, expected)),
                            atomicSnapshot, errors).ConfigureAwait(false);
                        return (1, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
                    }
                    deferredRestart = true;
                    errors.Add(tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                    applied.Add(new RollbackIntent(tweak, previous, expected));
                    return (2, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
                }
                if (tweak.Pending == expected) tweak.Pending = actual;
                tweak.Status = tweak.RestartRequired ? "Ověřeno • restart" : "Ověřeno";
                tweak.ExecutionState = tweak.RestartRequired
                    ? TweakExecutionState.RequiresRestart
                    : actual ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
            }
            applied.Add(new RollbackIntent(tweak, previous, expected));
            LogService.Info("tweaks", $"Applied {tweak.Id}={actual}");
            phaseStart = totalSw.ElapsedMilliseconds;
            try
            {
                await OperationJournalService.WriteAsync(id, "tweak",
                    expected ? "enable" : "disable", tweak.Id,
                    "Verified", tweak.Status, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception auditError)
            {
                // The actual Windows mutation was already verified.
                // Do NOT reach the outer catch/rollback for audit I/O.
                string warning = tweak.Name +
                    ": změna byla ověřena, ale auditní záznam se nepodařilo uložit.";
                auditWarnings.Add(warning);
                auditStopped = true;
                tweak.LastError = warning;
                tweak.Status = "Ověřeno • audit chybí";
                LogService.Error("tweaks", "Apply verified audit " + tweak.Id,
                    auditError);
            }
            journalMs += totalSw.ElapsedMilliseconds - phaseStart;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            errors.Add(tweak.Name + ": operace byla zrušena, vracím dávku.");
            await RefreshActualAfterFailureAsync(tweak, expected, CancellationToken.None);
            bool includeCurrentOnCancel = RustNativeCore.TryTweakEngineShouldIncludeCurrentInRollback(
                tweak.IsLoaded, tweak.Current, previous, out bool nativeCancelInclude)
                ? nativeCancelInclude
                : !(tweak.IsLoaded && tweak.Current == previous);
            var cancelRollbackTargets = !includeCurrentOnCancel
                ? (IEnumerable<RollbackIntent>)applied
                : applied.Append(new RollbackIntent(tweak, previous, expected));
            if (!includeCurrentOnCancel)
            {
                tweak.Status = tweak.Current ? "Aktivní" : "Výchozí / vypnuto";
                tweak.ExecutionState = tweak.Current ? TweakExecutionState.Applied : TweakExecutionState.NotApplied;
            }
            rolledBack = true;
            rollbackSucceeded = await RollbackBatchAsync(cancelRollbackTargets, atomicSnapshot, errors);
            if (transaction != null)
            {
                try
                {
                    await WriteAheadTransactionService.MarkAsync(transaction,
                        rollbackSucceeded ? "RolledBack" : "RollbackFailed",
                        "Apply cancelled").ConfigureAwait(false);
                }
                catch (Exception journalError)
                {
                    // Preserve the original user cancellation. An audit
                    // failure is logged but must not hide a partial native
                    // rollback or replace OperationCanceledException.
                    LogService.Error("tweaks",
                        "Cancelled apply transaction journal " + tweak.Id,
                        journalError);
                }
            }
            throw;
        }
        catch (Exception ex)
        {
            bool requiresElevation = IsElevationException(ex);
            tweak.LastError = ex.Message;
            tweak.ExecutionState = requiresElevation
                ? TweakExecutionState.RequiresElevation
                : TweakExecutionState.Failed;
            tweak.Status = requiresElevation
                ? "Vyžaduje oprávnění správce • " + id
                : "Selhalo • " + id;
            errors.Add(tweak.Name + ": " + ex.Message + " [" + id + "]");
            LogService.Error("tweaks", "Apply " + tweak.Id + " id=" + id, ex);
            try { await OperationJournalService.WriteAsync(id, "tweak", expected ? "enable" : "disable", tweak.Id, requiresElevation ? "RequiresElevation" : "Failed", ex.Message, CancellationToken.None); } catch { }
            await RefreshActualAfterFailureAsync(tweak, expected, token);
            bool includeCurrentOnFail = RustNativeCore.TryTweakEngineShouldIncludeCurrentInRollback(
                tweak.IsLoaded, tweak.Current, previous, out bool nativeFailInclude)
                ? nativeFailInclude
                : !(tweak.IsLoaded && tweak.Current == previous);
            var failRollbackTargets = !includeCurrentOnFail
                ? (IEnumerable<RollbackIntent>)applied
                : applied.Append(new RollbackIntent(tweak, previous, expected));
            rolledBack = true;
            rollbackSucceeded = await RollbackBatchAsync(failRollbackTargets, atomicSnapshot, errors);
            return (1, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
        }
        finally { tweak.IsBusy = false; }
        return (0, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs);
    }
}

