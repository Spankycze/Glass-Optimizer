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

    private static (bool Handled, bool Result, TweakDefinition Tweak, IOptimizerModule Module) RestoreSingleGatePhase(RestoreIntent intent, List<string> errors)
    {
        TweakDefinition tweak = intent.Tweak;
        if (!RestoreIntentStillCurrent(intent))
        {
            errors.Add(tweak.Name +
                ": stav nebo výběr se během čekání změnil, obnova nebyla provedena.");
            return (true, false, tweak, null!);
        }
        var module = OptimizerModuleRuntime.From(tweak);
        if (!module.CanRestoreOriginal)
        {
            errors.Add(tweak.Name + ": explicitní original-value revert není dostupný.");
            return (true, false, tweak, null!);
        }
        return (false, false, tweak, module);
    }

    private static async Task<(bool AuditFailed, bool RestoreFailed)> RestoreSingleBodyPhaseAsync(RestoreIntent intent, IOptimizerModule module, TweakDefinition tweak, string correlationId, List<string> errors, CancellationToken token)
    {
        bool auditFailed = false;
        bool restoreFailed = false;
        try
        {
            tweak.Status = "Vracím původní hodnotu…";
            // A loaded UI row can drift while waiting for the coordinator.
            // Fail closed if Windows changed externally, even if the
            // in-memory choice still matches the originally queued intent.
            // AI-owned restored definitions without prior UI detection
            // keep their separate exact-signature ownership checks.
            var (actual, userRestaged, restoredExecState) = await RestoreIntentVerifyPhaseAsync(intent, module, tweak, token).ConfigureAwait(false);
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
        return (auditFailed, restoreFailed);
    }
}

