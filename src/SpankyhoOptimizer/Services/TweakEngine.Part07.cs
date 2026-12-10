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

    private static async Task<(bool AuditStopped, bool DeferredRestart, long HistoryMs, bool RollbackSucceeded, bool RolledBack, long TxCommitMs)> CommitTweakBatchAsync(TweakDefinition[] dirty, IProgress<string>? progress, System.Diagnostics.Stopwatch totalSw, List<string> errors, List<string> auditWarnings, WriteAheadTransaction? transaction, TweakBatchItem[] batchSnapshot, bool auditStopped, bool deferredRestart, long historyMs, bool rollbackSucceeded, bool rolledBack, long txCommitMs)
    {
        long phaseStart = totalSw.ElapsedMilliseconds;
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
        return (auditStopped, deferredRestart, historyMs, rollbackSucceeded, rolledBack, txCommitMs);
    }
}

