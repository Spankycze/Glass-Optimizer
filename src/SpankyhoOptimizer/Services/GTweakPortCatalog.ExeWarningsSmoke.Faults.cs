using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RunExeWarningsFaultCasesAsync(ExeWarningsSmokeState state)
    {
        // 16. OFF with missing original refuses fallback deletion.
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("original receipt missing"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Writes == state.PriorWrites, "missing original");

        // 17. Both mutation and state.Restore error causes remain visible.
        bool compound = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true, state.Capture,
                _ => throw new IOException("apply failed"),
                _ => throw new UnauthorizedAccessException("rollback failed"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        ExeWarningsSmokeCheck(compound, "compound failures");

        // 18. Cancel after simulated first write; rollback uses uncancelled token.
        using var afterWrite = new CancellationTokenSource();
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true, state.Capture,
                _ =>
                {
                    afterWrite.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, afterWrite.Token);
        }
        catch (OperationCanceledException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Restores == 4, "cancelled write recovery");

        // 19-20. Already cancelled ON/OFF are no-ops.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int oldCaptures = state.Captures, oldRestores = state.Restores;
        bool preOn = false, preOff = false;
        try { await ExecuteExeWarningsMutationAsync(true, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOn = true; }
        ExeWarningsSmokeCheck(preOn && state.Writes == state.PriorWrites && state.Captures == oldCaptures &&
              state.Restores == oldRestores, "cancelled ON");
        try { await ExecuteExeWarningsMutationAsync(false, state.Capture, state.Apply, state.Restore, pre.Token); }
        catch (OperationCanceledException) { preOff = true; }
        ExeWarningsSmokeCheck(preOff && state.Restores == oldRestores, "cancelled OFF");

        // 21. Two original state.Restore targets are attempted independently.
        List<int> attempted = new();
        bool bothErrors = false;
        try
        {
            await RestoreExeWarningTargetsAsync((index, token) =>
            {
                ExeWarningsSmokeCheck(!token.IsCancellationRequested, "original restore cancelled");
                attempted.Add(index);
                if (index == 0) throw new IOException("LM restore failure");
                throw new InvalidOperationException("CU backup missing");
            });
        }
        catch (AggregateException ex) { bothErrors = ex.InnerExceptions.Count == 2; }
        ExeWarningsSmokeCheck(bothErrors && attempted.SequenceEqual(new[] { 0, 1 }),
            "independent HKLM and HKCU restore");

        // 22. Cancellation after backup but before the first write is safe.
        using var midCapture = new CancellationTokenSource();
        state.Failed = false;
        try
        {
            await ExecuteExeWarningsMutationAsync(true,
                _ =>
                {
                    midCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Apply, state.Restore, midCapture.Token);
        }
        catch (OperationCanceledException) { state.Failed = true; }
        ExeWarningsSmokeCheck(state.Failed && state.Writes == state.PriorWrites, "cancel after capture");
    }
}

