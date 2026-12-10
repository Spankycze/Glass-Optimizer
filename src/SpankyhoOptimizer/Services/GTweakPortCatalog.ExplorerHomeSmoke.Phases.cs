using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ExplorerHomeSmokeCheck(bool ok, string scenario)
    {
        if (!ok)
            throw new InvalidOperationException(
                "EXPLORER_HOME_MUTATION_SMOKE_FAIL: " + scenario);
    }

    private static void CheckExplorerHomeDefinitionCases()
    {
        // 1. Stable catalogue ID/metadata, no elevation and explicit revert.
        var tweak = ExplorerHomeTweak();
        ExplorerHomeSmokeCheck(tweak.Id == ExplorerHomeId && tweak.Section == "ui" &&
              !tweak.Recommended && !tweak.RequiresAdmin &&
              tweak.RestartRequired && tweak.RevertAsync is not null &&
              tweak.RevertMode == "Explicit", "catalog metadata");

        // 2-3. Durable original-presence metadata is unambiguous.
        ExplorerHomeSmokeCheck(DecodeExplorerHomeReceipt(EncodeExplorerHomeReceipt(true)),
            "pre-existing key receipt");
        ExplorerHomeSmokeCheck(!DecodeExplorerHomeReceipt(EncodeExplorerHomeReceipt(false)),
            "originally absent key receipt");

        // 4. Invalid, mixed-format or missing receipts must fail closed.
        bool badReceipt = false;
        try { _ = DecodeExplorerHomeReceipt("explorer-home-v1|other-id|1"); }
        catch (InvalidDataException) { badReceipt = true; }
        ExplorerHomeSmokeCheck(badReceipt, "invalid ownership record");

        // 5. Only an app-owned empty default state can be removed.
        ExplorerHomeSmokeCheck(CanRemoveExplorerHomeKey(false, true, true, false, false) &&
              !CanRemoveExplorerHomeKey(true, true, true, false, false) &&
              !CanRemoveExplorerHomeKey(false, false, true, false, false) &&
              !CanRemoveExplorerHomeKey(false, true, false, false, false) &&
              !CanRemoveExplorerHomeKey(false, true, true, true, false) &&
              !CanRemoveExplorerHomeKey(false, true, true, false, true),
              "no external key deletion");
    }

    private sealed class ExplorerHomeSmokeState
    {
        internal int Saves { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int BeforeWrite { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static ExplorerHomeSmokeState CreateExplorerHomeSmokeState()
    {
        var state = new ExplorerHomeSmokeState();
        state.Capture = _ =>
        {
            state.Saves++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            ExplorerHomeSmokeCheck(!token.IsCancellationRequested, "rollback token cancelled");
            state.Restores++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunExplorerHomeMutationCasesAsync(ExplorerHomeSmokeState state)
    {
        // 6. ON captures original before writing.
        await ExecuteExplorerHomeMutationAsync(
            true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ExplorerHomeSmokeCheck(state.Saves == 1 && state.Writes == 1 && state.Restores == 0, "successful ON");

        // 7. OFF state.Restores saved state only; it doesn't recapture or state.Write.
        await ExecuteExplorerHomeMutationAsync(
            false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ExplorerHomeSmokeCheck(state.Saves == 1 && state.Writes == 1 && state.Restores == 1, "successful OFF");

        // 8. Partial registry failure must attempt rollback.
        bool badWrite = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { badWrite = true; }
        ExplorerHomeSmokeCheck(badWrite && state.Restores == 2, "failed write rollback");

        // 9. Missing or wrong DWORD after state.Write also rolls back.
        bool badReadback = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("injected DWORD mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        ExplorerHomeSmokeCheck(badReadback && state.Restores == 3, "readback rollback");
    }

    private static async Task RunExplorerHomeFaultCasesAsync(ExplorerHomeSmokeState state)
    {
        // 10. A failed durable backup must not start a registry state.Write.
        state.BeforeWrite = state.Writes;
        bool captureFailed = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true,
                _ => throw new IOException("injected receipt disk failure"),
                state.Write, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureFailed = true; }
        ExplorerHomeSmokeCheck(captureFailed && state.Writes == state.BeforeWrite && state.Restores == 3,
              "backup persistence fail closed");

        // 11. OFF with a missing receipt never silently deletes user settings.
        bool missingOriginal = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(false, state.Capture, state.Write,
                _ => throw new InvalidOperationException("no ownership receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { missingOriginal = true; }
        ExplorerHomeSmokeCheck(missingOriginal && state.Writes == state.BeforeWrite, "missing receipt OFF");

        // 12. Preserve both original mutation and state.Restore exceptions.
        bool bothFailed = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ => throw new IOException("injected registry failure"),
                _ => throw new UnauthorizedAccessException("injected restore failure"),
                CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            bothFailed = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is UnauthorizedAccessException;
        }
        ExplorerHomeSmokeCheck(bothFailed, "combined mutation and restore errors");

        // 13. Post-state.Write cancellation always state.Restores using a fresh token.
        using var cancellation = new CancellationTokenSource();
        bool cancelledAfterWrite = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture,
                _ =>
                {
                    cancellation.Cancel();
                    return Task.CompletedTask;
                }, state.Restore, cancellation.Token);
        }
        catch (OperationCanceledException) { cancelledAfterWrite = true; }
        ExplorerHomeSmokeCheck(cancelledAfterWrite && state.Restores == 4, "cancelled mutation restore");

        // 14-15. Pre-cancelled ON/OFF must not touch anything.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        int beforeSave = state.Saves, beforeRestore = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true, state.Capture, state.Write, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        ExplorerHomeSmokeCheck(preOn && state.Saves == beforeSave &&
              state.Writes == state.BeforeWrite && state.Restores == beforeRestore, "pre-cancel ON");
        try
        {
            await ExecuteExplorerHomeMutationAsync(false, state.Capture, state.Write, state.Restore, pre.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ExplorerHomeSmokeCheck(preOff && state.Restores == beforeRestore, "pre-cancel OFF");

        // 16. Cancellation after state.Capture but before state.Write doesn't mutate.
        using var afterCapture = new CancellationTokenSource();
        bool cancelledCapture = false;
        try
        {
            await ExecuteExplorerHomeMutationAsync(true,
                _ =>
                {
                    afterCapture.Cancel();
                    return Task.CompletedTask;
                }, state.Write, state.Restore, afterCapture.Token);
        }
        catch (OperationCanceledException) { cancelledCapture = true; }
        ExplorerHomeSmokeCheck(cancelledCapture && state.Writes == state.BeforeWrite &&
              state.Restores == beforeRestore, "cancel before write");
    }
}

