using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ClassicMenuSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("CLASSIC_MENU_SMOKE_FAIL: " + scenario);
    }

    private static void CheckClassicMenuDefinitionCases()
    {
        // 1. Catalogue must expose the existing ID, reversible optional toggle.
        var tweak = ClassicContextMenu();
        ClassicMenuSmokeCheck(tweak.Id == ClassicMenuId && tweak.Section == "ui" &&
               !tweak.Recommended && !tweak.RequiresAdmin &&
               tweak.RestartRequired && tweak.RevertAsync is not null &&
               tweak.RevertMode == "Explicit", "catalogue wiring");

        // 2-4. Receipts distinguish a new CLSID, an existing root, and an existing leaf.
        var first = ParseClassicMenuReceipt(EncodeClassicMenuReceipt(false, false));
        ClassicMenuSmokeCheck(!first.RootExisted && !first.LeafExisted, "new root receipt");
        var second = ParseClassicMenuReceipt(EncodeClassicMenuReceipt(true, false));
        ClassicMenuSmokeCheck(second.RootExisted && !second.LeafExisted, "existing root receipt");
        var third = ParseClassicMenuReceipt(EncodeClassicMenuReceipt(true, true));
        ClassicMenuSmokeCheck(third.RootExisted && third.LeafExisted, "existing leaf receipt");

        // 5. Invalid or inconsistent ownership metadata must fail closed.
        bool invalidReceipt = false;
        try { _ = ParseClassicMenuReceipt("classic-menu-v1|0|1"); }
        catch (InvalidDataException) { invalidReceipt = true; }
        ClassicMenuSmokeCheck(invalidReceipt, "invalid ownership record");

        // 6. An owned leaf can be removed only with its exact expected contents.
        ClassicMenuSmokeCheck(CanRemoveClassicMenuLeaf(true, false, false) &&
               !CanRemoveClassicMenuLeaf(false, false, false) &&
               !CanRemoveClassicMenuLeaf(true, true, false) &&
               !CanRemoveClassicMenuLeaf(true, false, true), "safe leaf removal");
    }

    private sealed class ClassicMenuSmokeState
    {
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int PriorWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static ClassicMenuSmokeState CreateClassicMenuSmokeState()
    {
        var state = new ClassicMenuSmokeState();
        state.Capture = _ =>
        {
            state.Captures++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            ClassicMenuSmokeCheck(!ct.IsCancellationRequested, "cancelled rollback token");
            state.Restores++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunClassicMenuMutationCasesAsync(ClassicMenuSmokeState state)
    {
        // 7. ON must state.Capture before attempting to create/write a key.
        await ExecuteClassicMenuMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        ClassicMenuSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 0, "enable");

        // 8. OFF state.Restores prior state only, never recaptures or applies.
        await ExecuteClassicMenuMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        ClassicMenuSmokeCheck(state.Captures == 1 && state.Writes == 1 && state.Restores == 1, "disable");

        // 9. A partial registry mutation must state.Restore the original state.
        bool writeError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated registry write failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { writeError = true; }
        ClassicMenuSmokeCheck(writeError && state.Restores == 2, "partial write rollback");

        // 10. Failed readback is likewise a partial mutation.
        bool readbackError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture,
                _ => throw new InvalidDataException("simulated empty-value readback fault"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { readbackError = true; }
        ClassicMenuSmokeCheck(readbackError && state.Restores == 3, "readback rollback");
    }

    private static async Task RunClassicMenuFaultCasesAsync(ClassicMenuSmokeState state)
    {
        // 11. Failed original state.Capture/receipt persistence prevents all state.Writes.
        state.PriorWrites = state.Writes;
        bool captureError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true,
                _ => throw new IOException("simulated receipt persistence failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { captureError = true; }
        ClassicMenuSmokeCheck(captureError && state.Writes == state.PriorWrites && state.Restores == 3, "capture fail-closed");

        // 12. Failed OFF restoration propagates without fallback deletion.
        bool restoreError = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(false, state.Capture, state.Apply,
                _ => throw new UnauthorizedAccessException("simulated missing ownership"), CancellationToken.None);
        }
        catch (UnauthorizedAccessException) { restoreError = true; }
        ClassicMenuSmokeCheck(restoreError && state.Writes == state.PriorWrites, "unsafe delete prevented");

        // 13. Both original mutation and rollback errors are reported.
        bool compound = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated failed write"),
                _ => throw new InvalidDataException("simulated corrupted receipt"), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            compound = ex.InnerExceptions.Count == 2 &&
                       ex.InnerExceptions[0] is IOException &&
                       ex.InnerExceptions[1] is InvalidDataException;
        }
        ClassicMenuSmokeCheck(compound, "compound failure");

        // 14. Cancellation after a write uses uncancelled rollback.
        using var midWrite = new CancellationTokenSource();
        bool cancelled = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture, _ =>
            {
                midWrite.Cancel();
                return Task.CompletedTask;
            }, state.Restore, midWrite.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        ClassicMenuSmokeCheck(cancelled && state.Restores == 4, "cancelled write rollback");

        // 15. A pre-cancelled request must not touch state, ON or OFF.
        using var preCancelled = new CancellationTokenSource();
        preCancelled.Cancel();
        int lastCaptures = state.Captures, lastRestores = state.Restores;
        bool preOn = false, preOff = false;
        try
        {
            await ExecuteClassicMenuMutationAsync(true, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOn = true; }
        try
        {
            await ExecuteClassicMenuMutationAsync(false, state.Capture, state.Apply, state.Restore, preCancelled.Token);
        }
        catch (OperationCanceledException) { preOff = true; }
        ClassicMenuSmokeCheck(preOn && preOff && state.Captures == lastCaptures &&
               state.Writes == state.PriorWrites && state.Restores == lastRestores, "pre-cancelled both");
    }
}

