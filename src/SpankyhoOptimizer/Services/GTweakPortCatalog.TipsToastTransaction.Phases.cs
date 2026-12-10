using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void TipsToastSmokeEnsure(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("TIPS_TOAST_MUTATION: " + reason);
    }

    private static async Task RunTipsToastSmokeCases14Async(Func<CancellationToken, Task> capture, Func<CancellationToken, Task> write, Func<string, CancellationToken, Task<bool>> restore, List<string> restored, int[] counters)
    {
        // 1: Healthy opt-in counters[1] once and never attempts rollback.
        await ExecuteTipsToastMutationAsync(true, capture, write, restore, CancellationToken.None);
        TipsToastSmokeEnsure(counters[0] == 1 && counters[1] == 1 && restored.Count == 0, "successful enable");

        // 2: Disable restores both without recapturing or modifying Windows.
        await ExecuteTipsToastMutationAsync(false, capture, write, restore, CancellationToken.None);
        TipsToastSmokeEnsure(counters[0] == 1 && counters[1] == 1 && restored.SequenceEqual(TipsToastBackupIds),
            "disable restores both");
        restored.Clear();

        // 3: Simulated failure after the first registry write recovers both.
        bool failedWrite = false;
        try
        {
            await ExecuteTipsToastMutationAsync(true, capture,
                _ => throw new IOException("injected second-key failure"), restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        TipsToastSmokeEnsure(failedWrite && restored.SequenceEqual(TipsToastBackupIds), "partial write rollback");
        restored.Clear();

        // 4: A bad readback is treated identically to a failed write.
        bool failedReadback = false;
        try
        {
            await ExecuteTipsToastMutationAsync(true, capture,
                _ => throw new InvalidDataException("injected readback mismatch"), restore, CancellationToken.None);
        }
        catch (InvalidDataException) { failedReadback = true; }
        TipsToastSmokeEnsure(failedReadback && restored.SequenceEqual(TipsToastBackupIds), "readback rollback");
        restored.Clear();
    }

    private static async Task RunTipsToastSmokeCases58Async(Func<CancellationToken, Task> capture, Func<CancellationToken, Task> write, Func<string, CancellationToken, Task<bool>> restore, List<string> restored, int[] counters)
    {
        // 5: Even a broken first rollback must not skip the other original.
        bool partialRestoreReported = false;
        try
        {
            await ExecuteTipsToastMutationAsync(false, capture, write, (id, _) =>
            {
                restored.Add(id);
                return id == TipsToastBackupIds[0]
                    ? Task.FromException<bool>(new IOException("injected restore fault"))
                    : Task.FromResult(false);
            }, CancellationToken.None);
        }
        catch (AggregateException ex) { partialRestoreReported = ex.InnerExceptions.Count == 2; }
        TipsToastSmokeEnsure(partialRestoreReported && restored.SequenceEqual(TipsToastBackupIds),
            "independent rollback failure");
        restored.Clear();

        // 6: Cancellation during a write does not cancel rollback.
        using var cts = new CancellationTokenSource();
        bool cancellation = false;
        try
        {
            await ExecuteTipsToastMutationAsync(true, capture, _ =>
            {
                cts.Cancel();
                return Task.CompletedTask;
            }, restore, cts.Token);
        }
        catch (OperationCanceledException) { cancellation = true; }
        TipsToastSmokeEnsure(cancellation && restored.SequenceEqual(TipsToastBackupIds), "cancellation rollback");
        restored.Clear();

        // 7: Mutation fault and failed rollback must both be retained.
        bool combinedFault = false;
        try
        {
            await ExecuteTipsToastMutationAsync(true, capture,
                _ => throw new IOException("injected mutation failure"),
                (id, _) => Task.FromResult(id != TipsToastBackupIds[1]), CancellationToken.None);
        }
        catch (AggregateException ex)
        {
            combinedFault = ex.InnerExceptions.Count == 2 &&
                ex.InnerExceptions[0] is IOException &&
                ex.InnerExceptions[1] is AggregateException;
        }
        TipsToastSmokeEnsure(combinedFault, "combined fault reporting");

        // 8: Failure to save either backup cannot perform any Windows write.
        int before = counters[1];
        bool captureFault = false;
        try
        {
            await ExecuteTipsToastMutationAsync(true,
                _ => throw new IOException("injected backup persistence failure"), write,
                restore, CancellationToken.None);
        }
        catch (IOException) { captureFault = true; }
        TipsToastSmokeEnsure(captureFault && counters[1] == before, "no mutation after backup fault");
    }
}

