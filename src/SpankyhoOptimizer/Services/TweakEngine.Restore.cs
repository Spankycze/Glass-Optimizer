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
    // Restore-original uses the same queued engine as Apply. Freeze the
    // caller's selection before waiting for the exclusive coordinator; the
    // AI recovery path can pass a not-yet-detected definition, so IsLoaded
    // is compared with its snapshot rather than required to be true.
    private readonly record struct RestoreIntent(
        TweakDefinition Tweak, bool Current, bool Pending, bool IsLoaded);

    private static bool RestoreIntentStillCurrent(RestoreIntent intent)
    {
        if (RustNativeCore.TryTweakEngineRestoreIntentIsCurrent(
                intent.Tweak.IsBusy,
                intent.Tweak.Current, intent.Current,
                intent.Tweak.Pending, intent.Pending,
                intent.Tweak.IsLoaded, intent.IsLoaded,
                out bool isCurrent))
            return isCurrent;
        return !intent.Tweak.IsBusy &&
            intent.Tweak.Current == intent.Current &&
            intent.Tweak.Pending == intent.Pending &&
            intent.Tweak.IsLoaded == intent.IsLoaded;
    }

    public Task<IReadOnlyList<string>> RestoreOriginalAsync(IEnumerable<TweakDefinition> tweaks, CancellationToken token = default)
    {
        // Do not silently drop a selected tweak with no original-value
        // revert: the batch must explicitly reject it before any native write.
        RestoreIntent[] intents = tweaks
            // Deduplicate repeated references, not distinct definitions
            // with the same ID; restoration must reject those explicitly.
            .Distinct()
            .Select(x => new RestoreIntent(x, x.Current, x.Pending, x.IsLoaded)).ToArray();
        return OperationCoordinator.RunExclusiveAsync<IReadOnlyList<string>>(
            "tweak-engine",
            ct => RestoreOriginalCoreAsync(intents, ct),
            TimeSpan.FromMinutes(10),
            token);
    }

    private static readonly System.Buffers.SearchValues<char> RestoreBatchDelimiters =
        System.Buffers.SearchValues.Create("\t\r\n");

    private static async Task<IReadOnlyList<string>> RestoreOriginalCoreAsync(RestoreIntent[] intents, CancellationToken token)
    {
        var errors = new List<string>();
        // Fail closed before restoring anything: the original-value backup
        // belongs to an ID, so two different definitions sharing an ID
        // cannot safely restore each other's Windows state.
        bool canUseNativeRestoreBatch = true;
        var restoreRowsBuilder = new System.Text.StringBuilder(intents.Length * 64);
        foreach (RestoreIntent intent in intents)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition c = intent.Tweak;
            string id = c.Id ?? string.Empty;
            string regPath = c.RegistryPath ?? string.Empty;
            string regValue = c.RegistryValueName ?? string.Empty;
            if (id.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0 ||
                regPath.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0 ||
                regValue.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0)
            {
                canUseNativeRestoreBatch = false;
                break;
            }
            restoreRowsBuilder.Append(id).Append('\t')
                .Append(c.RegistryHive.HasValue ? '1' : '0').Append('\t')
                .Append(c.RegistryHive.HasValue ? (int)c.RegistryHive.Value : 0).Append('\t')
                .Append(regPath).Append('\t')
                .Append(regValue).Append('\t')
                .Append(c.RevertAsync != null ? '1' : '0').Append('\n');
        }
        if (canUseNativeRestoreBatch &&
            RustNativeCore.TryTweakEngineValidateRestoreBatch(
                restoreRowsBuilder.ToString(), out int batchCode, out int failedIdx))
        {
            if (batchCode == RustNativeCore.TweakRestoreBatchErrDuplicateOrEmptyId)
                return new[] { "Obnova zablokována: duplicitní nebo prázdná identita tweaku." };
            if (batchCode == RustNativeCore.TweakRestoreBatchErrDuplicateRegistryTarget)
                return new[] { "Obnova zablokována: více tweaků míří na stejnou hodnotu registru." };
            if (batchCode == RustNativeCore.TweakRestoreBatchErrMissingRevert &&
                failedIdx >= 0 && failedIdx < intents.Length)
                return new[] { intents[failedIdx].Tweak.Name +
                    ": obnova zablokována: explicitní original-value revert není dostupný." };
        }
        else
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenRegistryTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RestoreIntent intent in intents)
            {
                token.ThrowIfCancellationRequested();
                TweakDefinition candidate = intent.Tweak;
                if (string.IsNullOrWhiteSpace(candidate.Id) || !seenIds.Add(candidate.Id))
                    return new[] { "Obnova zablokována: duplicitní nebo prázdná identita tweaku." };
                if (candidate.RegistryHive is { } hive &&
                    !string.IsNullOrWhiteSpace(candidate.RegistryPath) &&
                    !string.IsNullOrWhiteSpace(candidate.RegistryValueName) &&
                    !seenRegistryTargets.Add(
                        $"{(int)hive}|{candidate.RegistryPath.TrimEnd('\\')}|{candidate.RegistryValueName}"))
                    return new[] { "Obnova zablokována: více tweaků míří na stejnou hodnotu registru." };
                // Validate the WHOLE batch, not just the next item. Otherwise a
                // later unsupported restore could strand already-restored items.
                if (candidate.RevertAsync == null)
                    return new[] { candidate.Name +
                        ": obnova zablokována: explicitní original-value revert není dostupný." };
            }
        }
        // Reject an already-stale later item before restoring an earlier
        // item. Keep the per-item recheck below for changes during I/O.
        if (intents.Any(intent => !RestoreIntentStillCurrent(intent)))
            return new[] { "Obnova zablokována: výběr nebo stav některého tweaku se během čekání změnil." };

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
        return errors;
    }
}
