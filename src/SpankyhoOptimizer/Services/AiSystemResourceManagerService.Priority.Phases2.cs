using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    public static async Task RestoreAllNowAsyncPhase(CancellationToken token = default)
    {
        var service = new AiSystemResourceManagerService();
        if (!service._journalLoadHealthy)
            throw new InvalidOperationException(
                "Obnovu nelze bezpečně spustit: záznam vlastnictví AI změn není čitelný.");

        bool journalCommitted = false;
        Exception? coreFailure = null;
        Exception? appFailure = null;
        try
        {
            // Core Windows resources and optional third-party apps have
            // independent ownership journals. Attempt BOTH groups even if
            // one has a recoverable failure; an error in security/power
            // restore must not strand the Firefox or Steam recovery path.
            try
            {
                await RestoreAllCorePhaseAsync(service, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                coreFailure = ex;
                LogService.Error("ai-system", "Core Restore all partly failed", ex);
            }

            appFailure = await RestoreAllThirdPartyPhaseAsync(service, token);
        }
        finally
        {
            // A partial restore changes ownership records even when a later
            // service/task fails or cancellation arrives. Always commit what
            // was actually restored; keep unresolved entries in the journal.
            journalCommitted = service.PersistItems(unchangedIsSuccess: true);
            service.WriteHealth(LoadConfig(), 0, false, false);
        }

        if (!journalCommitted)
            throw new IOException(
                "Obnova AI nebyla bezpečně potvrzena uloženým záznamem. Další obnova je nutná.");

        int stillManaged = service._items.Values.Count(x => x.Managed);
        bool pendingRecovery =
            AiPendingTrialSelectionPolicy.HasInterruptedOrPendingJournal(service._items.Values);
        if (stillManaged != 0 || pendingRecovery || coreFailure != null || appFailure != null)
        {
            var problems = new List<string>(3);
            if (stillManaged != 0 || pendingRecovery)
                problems.Add($"Spravovaných položek zbývá: {stillManaged}; obnova čeká: {pendingRecovery}.");
            if (coreFailure != null)
                problems.Add("Windows: " + coreFailure.GetBaseException().Message);
            if (appFailure != null)
                problems.Add("Aplikace: " + appFailure.GetBaseException().Message);
            throw new InvalidOperationException(
                "Obnova AI není dokončená. " + string.Join(" ", problems) +
                " Nedokončené položky zůstávají evidované.");
        }
    }
}

