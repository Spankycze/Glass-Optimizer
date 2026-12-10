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

    private static async Task<(IReadOnlyList<string>? Failure, long PreflightMs)> ValidateTweakBatchPreflightAsync(TweakDefinition[] dirty, ApplyIntent[] intents, CancellationToken token, IProgress<string>? progress, System.Diagnostics.Stopwatch totalSw, List<string> errors, long preflightMs)
    {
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
            return (errors, preflightMs);

        // Even before preflight, reject a queue that no longer represents
        // the values the user selected. Nothing has been written yet.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return (new[] { "Výběr tweaků se mezitím změnil. Zkontroluj a potvrď jej znovu." }, preflightMs);

        // Fail before capturing backups or opening a registry transaction if
        // distinct UI rows contain duplicate IDs or conflicting native
        // targets. The full hardware/version preflight remains asynchronous.
        var batchConflicts = TweakPreflightService.FindBatchConflicts(dirty, token);
        if (batchConflicts.Any(x => x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)))
            return (batchConflicts.Where(x => x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase))
                .Select(x => $"{x.Name}: {x.Message}").ToArray(), preflightMs);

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
            return (staticBlocks.Select(x => $"{x.Name}: {x.Message}").ToArray(), preflightMs);
        }

        // Missing dependencies and incompatible selected values are known
        // without native I/O. Never persist backups for a rejected batch.
        var dependencyBlocks = TweakPreflightService.FindDependencyBlocks(dirty, token);
        if (dependencyBlocks.Count != 0)
            return (dependencyBlocks.Select(x => $"{x.Name}: {x.Message}").ToArray(), preflightMs);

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
            return (errors, preflightMs);
        }

        // Avoid even backup persistence if the user restaged a selection
        // while the asynchronous full preflight was running.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return (new[] { "Během přípravy se změnila některá hodnota. Dávka nebyla spuštěna." }, preflightMs);

        return (null, preflightMs);
    }

    private static async Task<(IReadOnlyList<string>? Failure, RegistryAtomicSnapshot AtomicSnapshot, WriteAheadTransaction? Transaction, long BackupMs, long SnapshotMs, long TxBeginMs)> BackupAndBeginTweakTransactionAsync(TweakDefinition[] dirty, ApplyIntent[] intents, CancellationToken token, IProgress<string>? progress, System.Diagnostics.Stopwatch totalSw, long backupMs, long snapshotMs, long txBeginMs)
    {
        long phaseStart = totalSw.ElapsedMilliseconds;
        progress?.Report("Backup");
        phaseStart = totalSw.ElapsedMilliseconds;
        await TweakFactory.Backups.SaveOriginalBatchAsync(dirty, token).ConfigureAwait(false);
        backupMs = totalSw.ElapsedMilliseconds - phaseStart;
        progress?.Report("Snapshot");
        // A selection may also change during backup I/O. Never open a native
        // transaction for intents that no longer match the confirmed values.
        if (intents.Any(x => !IntentStillCurrent(x)))
            return (new[] { "Během přípravy se změnila některá hodnota. Dávka nebyla spuštěna." }, null!, null, backupMs, snapshotMs, txBeginMs);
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
        return (null, atomicSnapshot, transaction, backupMs, snapshotMs, txBeginMs);
    }
}

