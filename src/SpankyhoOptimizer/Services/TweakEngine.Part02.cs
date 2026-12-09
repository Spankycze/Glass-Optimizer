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
    private static async Task<IReadOnlyList<string>> ApplyCoreAsync(
        ApplyIntent[] intents, CancellationToken token, IProgress<string>? progress)
    {
        TweakDefinition[] dirty = intents.Select(x => x.Tweak).ToArray();
        var totalSw = System.Diagnostics.Stopwatch.StartNew();
        long preflightMs = 0, backupMs = 0, snapshotMs = 0, txBeginMs = 0, backendMs = 0, verifyMs = 0, journalMs = 0, historyMs = 0, txCommitMs = 0;
        var errors = new List<string>();
        // Native-write outcomes must not be reclassified as failed merely
        // because optional audit/history persistence fails afterwards.
        var auditWarnings = new List<string>();
        // Verified native changes remain applied if their audit write fails,
        // but no later item may be applied without a reliable audit trail.
        bool auditStopped = false;
        bool deferredRestart = false;
        bool rolledBack = false;
        bool rollbackSucceeded = true;

        foreach (TweakDefinition blocked in dirty.Where(AiAutomaticMutationGuard.Blocks))
        {
            string reason = AiAutomaticMutationGuard.Reason(blocked);
            blocked.Status = "Ruční správa";
            blocked.ExecutionState = TweakExecutionState.Failed;
            blocked.LastError = reason;
            errors.Add(blocked.Name + ": " + reason);
            LogService.Info("ai-guard", $"BLOCKED automatic mutation id={blocked.Id} section={blocked.Section} group={blocked.Group}");
        }
        if (errors.Count != 0)
            return errors;

        // Even before preflight, reject a queue that no longer represents
        // the values the user selected. Nothing has been written yet.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return new[] { "Výběr tweaků se mezitím změnil. Zkontroluj a potvrď jej znovu." };

        // Fail before capturing backups or opening a registry transaction if
        // distinct UI rows contain duplicate IDs or conflicting native
        // targets. The full hardware/version preflight remains asynchronous.
        var batchConflicts = TweakPreflightService.FindBatchConflicts(dirty, token);
        if (batchConflicts.Any(x => x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)))
            return batchConflicts.Where(x => x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase))
                .Select(x => $"{x.Name}: {x.Message}").ToArray();

        // Do not write a backup for tweaks already known to be unsupported
        // on this Windows build or missing a required OS capability.
        var staticBlocks = TweakPreflightService.FindStaticCompatibilityBlocks(dirty, token);
        if (staticBlocks.Count != 0)
        {
            foreach (var block in staticBlocks)
            {
                var matched = dirty.FirstOrDefault(x => string.Equals(x.Id, block.TweakId, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                {
                    matched.Status = "Nepodporováno • " + block.Message;
                    matched.ExecutionState = TweakExecutionState.Unsupported;
                    matched.LastError = block.Message;
                }
            }
            return staticBlocks.Select(x => $"{x.Name}: {x.Message}").ToArray();
        }

        // Missing dependencies and incompatible selected values are known
        // without native I/O. Never persist backups for a rejected batch.
        var dependencyBlocks = TweakPreflightService.FindDependencyBlocks(dirty, token);
        if (dependencyBlocks.Count != 0)
            return dependencyBlocks.Select(x => $"{x.Name}: {x.Message}").ToArray();

        progress?.Report("Preflight");
        long phaseStart = totalSw.ElapsedMilliseconds;
        // A dynamic hardware/compatibility rejection must not persist any
        // original-value backups for a batch that will never be applied.
        // Serialize these phases instead of overlapping backup disk I/O
        // with full preflight: fail-closed admission takes priority here.
        var preflight = await TweakPreflightService.ValidateAsync(dirty, token).ConfigureAwait(false);
        preflightMs = totalSw.ElapsedMilliseconds - phaseStart;
        foreach (var warning in preflight.Issues.Where(x => x.Severity.Equals("Warn", StringComparison.OrdinalIgnoreCase)))
            LogService.Info("preflight", $"{warning.TweakId}: {warning.Message}");
        if (!preflight.CanApply)
        {
            foreach (var block in preflight.Issues.Where(x => x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)))
            {
                var matched = dirty.FirstOrDefault(x => string.Equals(x.Id, block.TweakId, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                {
                    bool unsupported = RustNativeCore.TryTweakEngineIsUnsupportedPreflightMessage(
                        block.Message, out bool nativeUnsupported)
                        ? nativeUnsupported
                        : block.Message.Contains("Windows build", StringComparison.OrdinalIgnoreCase) ||
                          block.Message.Contains("compatibility", StringComparison.OrdinalIgnoreCase) ||
                          block.Message.Contains("Hardware scope", StringComparison.OrdinalIgnoreCase) ||
                          block.Message.Contains("provider není", StringComparison.OrdinalIgnoreCase);
                    matched.ExecutionState = unsupported ? TweakExecutionState.Unsupported : TweakExecutionState.Failed;
                    if (unsupported) matched.Status = "Nepodporováno • " + block.Message;
                    matched.LastError = block.Message;
                }
                errors.Add($"{block.Name}: {block.Message}");
            }
            return errors;
        }

        // Avoid even backup persistence if the user restaged a selection
        // while the asynchronous full preflight was running.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return new[] { "Během přípravy se změnila některá hodnota. Dávka nebyla spuštěna." };

        progress?.Report("Backup");
        phaseStart = totalSw.ElapsedMilliseconds;
        await TweakFactory.Backups.SaveOriginalBatchAsync(dirty, token).ConfigureAwait(false);
        backupMs = totalSw.ElapsedMilliseconds - phaseStart;
        progress?.Report("Snapshot");
        // A selection may also change during backup I/O. Never open a native
        // transaction for intents that no longer match the confirmed values.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return new[] { "Během přípravy se změnila některá hodnota. Dávka nebyla spuštěna." };
        phaseStart = totalSw.ElapsedMilliseconds;
        var atomicSnapshot = RegistryAtomicSnapshot.Capture(dirty);
        snapshotMs = totalSw.ElapsedMilliseconds - phaseStart;
        phaseStart = totalSw.ElapsedMilliseconds;
        var transaction = dirty.Length > 0
            ? await WriteAheadTransactionService.BeginItemsAsync(
                intents.Select(x => new WriteAheadTweakItem(
                    x.Tweak.Id, x.Tweak.Name, x.Tweak.Section,
                    x.Previous, x.Expected, x.Tweak.TechnicalTarget)),
                token).ConfigureAwait(false)
            : null;
        txBeginMs = totalSw.ElapsedMilliseconds - phaseStart;
        using var registryBatch = RegistryBatchScope.Begin();
        var applied = new List<RollbackIntent>();
        var batchSnapshot = intents.Select(x =>
            new TweakBatchItem(x.Tweak.Id, x.Tweak.Name, x.Tweak.Section,
                x.Previous, x.Expected)).ToArray();
        progress?.Report("Apply");
        foreach (ApplyIntent intent in intents)
        {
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
                break;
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
                        break;
                    }
                    if (verifyTransition.Action == RustNativeCore.TweakVerifyActionDeferredRestartContinue)
                    {
                        deferredRestart = true;
                        errors.Add(tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                        applied.Add(new RollbackIntent(tweak, previous, expected));
                        continue;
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
                            break;
                        }
                        deferredRestart = true;
                        errors.Add(tweak.Name + ": Změna čeká na restart; Windows aktuální stav nepotvrdil.");
                        applied.Add(new RollbackIntent(tweak, previous, expected));
                        continue;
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
                break;
            }
            finally { tweak.IsBusy = false; }
            // Keep the verified native result, but do not write another tweak
            // after its audit record became unavailable. History contains
            // all requested intents, so a stopped partial batch must skip it.
            if (auditStopped) break;
        }
        if (errors.Count == 0 && !auditStopped) progress?.Report("Commit");
        string historyArea = dirty.FirstOrDefault()?.Section ?? "tweaks";
        bool shouldRecordHistory = RustNativeCore.TryTweakEngineShouldRecordBatchHistory(
            errors.Count, auditStopped, batchSnapshot.Length, historyArea, out bool nativeRecordHistory)
            ? nativeRecordHistory
            : errors.Count == 0 && !auditStopped && batchSnapshot.Length > 0 &&
              !historyArea.Equals("smoke", StringComparison.OrdinalIgnoreCase);
        if (shouldRecordHistory)
        {
            phaseStart = totalSw.ElapsedMilliseconds;
            try
            {
                await TweakBatchHistoryService.AddAsync(
                    historyArea, batchSnapshot, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception historyError)
            {
                // History is auxiliary. Complete write-ahead ownership
                // even when the optional UI history cannot be saved.
                auditWarnings.Add(
                    "Změny Windows byly provedeny, ale historii dávky nelze uložit.");
                LogService.Error("tweaks", "Apply batch history " + historyArea,
                    historyError);
            }
            historyMs = totalSw.ElapsedMilliseconds - phaseStart;
        }
        if (transaction != null)
        {
            phaseStart = totalSw.ElapsedMilliseconds;
            try
            {
                // Audit loss leaves an incomplete batch requiring manual
                // reconciliation, NOT a fully committed transaction. Prior
                // verified writes remain untouched; do not falsely roll back.
                string txStatus;
                string txDetail;
                if (RustNativeCore.TryTweakEngineClassifyTxFinalStatus(
                        auditStopped, errors.Count, rolledBack, rollbackSucceeded, deferredRestart,
                        out int txStatusCode, out int txSummaryKind))
                {
                    txStatus = txStatusCode switch
                    {
                        RustNativeCore.TweakTxStatusCommitted => "Committed",
                        RustNativeCore.TweakTxStatusRolledBack => "RolledBack",
                        RustNativeCore.TweakTxStatusRollbackFailed => "RollbackFailed",
                        RustNativeCore.TweakTxStatusPendingRestart => "PendingRestart",
                        _ => "Failed"
                    };
                    txDetail = txSummaryKind switch
                    {
                        RustNativeCore.TweakTxSummaryAuditWarnings => string.Join(" | ", auditWarnings),
                        RustNativeCore.TweakTxSummaryVerifiedApply => "Verified apply",
                        _ => string.Join(" | ", errors)
                    };
                }
                else
                {
                    txStatus = auditStopped ? "Failed" : errors.Count == 0 ? "Committed" : rolledBack
                        ? (rollbackSucceeded ? "RolledBack" : "RollbackFailed")
                        : deferredRestart ? "PendingRestart" : "Failed";
                    txDetail = auditStopped ? string.Join(" | ", auditWarnings)
                        : errors.Count == 0 ? "Verified apply" : string.Join(" | ", errors);
                }
                await WriteAheadTransactionService.MarkAsync(transaction, txStatus, txDetail)
                    .ConfigureAwait(false);
            }
            catch (Exception transactionError)
            {
                // Never claim a successful write-ahead finalization when it
                // failed. Native changes must not be re-run from here.
                auditWarnings.Add(
                    "Změny Windows byly provedeny nebo vráceny, ale stav transakčního záznamu nebyl uložen; vyžaduje ověření.");
                LogService.Error("tweaks", "Apply transaction finalization",
                    transactionError);
            }
            txCommitMs = totalSw.ElapsedMilliseconds - phaseStart;
        }
        LogService.Info("performance", $"APPLY_PHASE count={dirty.Length} errors={errors.Count} auditWarnings={auditWarnings.Count} preflightMs={preflightMs} backupMs={backupMs} snapshotMs={snapshotMs} txBeginMs={txBeginMs} backendMs={backendMs} verifyMs={verifyMs} journalMs={journalMs} historyMs={historyMs} txCommitMs={txCommitMs} totalMs={totalSw.ElapsedMilliseconds}");
        if (auditWarnings.Count != 0) errors.AddRange(auditWarnings);
        return errors;
    }
}
