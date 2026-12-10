using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static async Task RunNicAbSafetySmokeAsyncPhase()
    {
        var guard = new NicAbMutationGuard();
        bool driverState = false;
        try
        {
            await guard.ApplyTrialAsync(() =>
            {
                driverState = true;
                throw new InvalidOperationException("synthetic post-write driver failure");
            });
            throw new InvalidOperationException("Synthetic post-write failure was ignored.");
        }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic post-write driver failure") { }
        if (!guard.MayHaveChanged || !driverState)
            throw new InvalidOperationException("NIC A/B missed partially applied driver mutation.");

        bool simulatedRollbackFailed = false;
        try
        {
            await guard.RestoreAsync(() =>
            {
                simulatedRollbackFailed = true;
                throw new InvalidOperationException("synthetic rollback failure");
            });
        }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic rollback failure") { }
        if (!simulatedRollbackFailed || !guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B lost pending rollback after restore failure.");
        await guard.RestoreAsync(() => { driverState = false; return Task.CompletedTask; });
        guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true);
        if (guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B retained a confirmed completed rollback.");

        await guard.ApplyTrialAsync(() => { driverState = true; return Task.CompletedTask; });
        bool mismatchRejected = false;
        try { guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true); }
        catch (InvalidOperationException) { mismatchRejected = true; }
        if (!mismatchRejected || !guard.MayHaveChanged)
            throw new InvalidOperationException("NIC A/B accepted incorrect driver read-back.");

        await guard.RestoreAsync(() => { driverState = false; return Task.CompletedTask; });
        guard.ConfirmReadback(driverState, expected: false, restoredOriginal: true);
        LogService.Info("network",
            "NIC_AB_SAFETY_SMOKE_OK partialWriteRollback=true rollbackRetry=true readbackRequired=true nicWrites=0");
    }
}

