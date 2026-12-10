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
        var state = new TweakIntentState
        {
            Token = token, Progress = progress, TotalSw = totalSw, Errors = errors,
            AuditWarnings = auditWarnings, Applied = applied, AtomicSnapshot = atomicSnapshot,
            Transaction = transaction, Intent = intent, AuditStopped = auditStopped,
            BackendMs = backendMs, DeferredRestart = deferredRestart, JournalMs = journalMs,
            RollbackSucceeded = rollbackSucceeded, RolledBack = rolledBack, VerifyMs = verifyMs,
            PhaseStart = phaseStart, Tweak = tweak, Expected = expected, Previous = previous, Id = id
        };
        using var scope = LogService.BeginScope("tweak:" + tweak.Id, id);
        try
        {
            return await ApplyTweakIntentBodyAsync(state);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await RollbackCancelledIntentAsync(state);
            throw;
        }
        catch (Exception ex)
        {
            return await ApplyIntentFailureAsync(state, ex);
        }
        finally { tweak.IsBusy = false; }
    }
}

