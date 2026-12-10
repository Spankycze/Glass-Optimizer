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

        (var preflightFailure, preflightMs) = await ValidateTweakBatchPreflightAsync(dirty, intents, token, progress, totalSw, errors, preflightMs).ConfigureAwait(false);
        if (preflightFailure is { } preflightErrors)
            return preflightErrors;

        (var backupFailure, var atomicSnapshot, var transaction, backupMs, snapshotMs, txBeginMs) = await BackupAndBeginTweakTransactionAsync(dirty, intents, token, progress, totalSw, backupMs, snapshotMs, txBeginMs).ConfigureAwait(false);
        if (backupFailure is { } bf) return bf;

        using var registryBatch = RegistryBatchScope.Begin();
        var applied = new List<RollbackIntent>();
        var batchSnapshot = intents.Select(x =>
            new TweakBatchItem(x.Tweak.Id, x.Tweak.Name, x.Tweak.Section,
                x.Previous, x.Expected)).ToArray();
        progress?.Report("Apply");
        foreach (ApplyIntent intent in intents)
        {
            (var intentFlow, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs) = await ApplyTweakIntentAsync(token, progress, totalSw, errors, auditWarnings, applied, atomicSnapshot, transaction, intent, auditStopped, backendMs, deferredRestart, journalMs, rollbackSucceeded, rolledBack, verifyMs).ConfigureAwait(false);
            if (intentFlow == 1) break;
            if (intentFlow == 2) continue;
            // Keep the verified native result, but do not write another tweak
            // after its audit record became unavailable. History contains
            // all requested intents, so a stopped partial batch must skip it.
            if (auditStopped) break;
        }

        (auditStopped, deferredRestart, historyMs, rollbackSucceeded, rolledBack, txCommitMs) = await CommitTweakBatchAsync(dirty, progress, totalSw, errors, auditWarnings, transaction, batchSnapshot, auditStopped, deferredRestart, historyMs, rollbackSucceeded, rolledBack, txCommitMs).ConfigureAwait(false);

        LogService.Info("performance", $"APPLY_PHASE count={dirty.Length} errors={errors.Count} auditWarnings={auditWarnings.Count} preflightMs={preflightMs} backupMs={backupMs} snapshotMs={snapshotMs} txBeginMs={txBeginMs} backendMs={backendMs} verifyMs={verifyMs} journalMs={journalMs} historyMs={historyMs} txCommitMs={txCommitMs} totalMs={totalSw.ElapsedMilliseconds}");
        if (auditWarnings.Count != 0) errors.AddRange(auditWarnings);
        return errors;
    }
}
