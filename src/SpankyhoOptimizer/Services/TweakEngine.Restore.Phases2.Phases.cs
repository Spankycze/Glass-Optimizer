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

    private static async Task<(bool Actual, bool UserRestaged, TweakExecutionState RestoredExecState)> RestoreIntentVerifyPhaseAsync(
        RestoreIntent intent, IOptimizerModule module, TweakDefinition tweak, CancellationToken token)
    {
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
        return (actual, userRestaged, restoredExecState);
    }

    private static async Task<bool> RestoreSingleIntentAsync(
        RestoreIntent intent, List<string> errors, CancellationToken token)
    {
        var (gateHandled, gateResult, tweak, module) = RestoreSingleGatePhase(intent, errors);
        if (gateHandled) return gateResult;
        tweak.IsBusy = true;
        string correlationId = ErrorService.NewCorrelationId();
        using var scope = LogService.BeginScope("tweak-revert:" + tweak.Id, correlationId);
        var flags = await RestoreSingleBodyPhaseAsync(intent, module, tweak, correlationId, errors, token).ConfigureAwait(false);
        return !flags.AuditFailed && !flags.RestoreFailed;
    }
}

