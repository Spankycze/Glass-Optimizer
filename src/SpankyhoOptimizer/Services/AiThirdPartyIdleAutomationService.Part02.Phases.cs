using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    internal async Task RestoreOwnedNowAsyncPhase(CancellationToken token, int maxRestorePasses, int priorOwners)
    {
        for (int pass = 0; pass < maxRestorePasses; pass++)
        {
            token.ThrowIfCancellationRequested();
            // A previously unsuccessful OFF tick may be cooling down;
            // explicit restoration is a fresh user-requested attempt.
            _lastScanUtc = DateTime.MinValue;
            _lastFailedOffRestoreUtc = default;
            await TickAsync(new AiSystemRuntimeConfig(Enabled: false),
                canOptimizeNow: false, gameActive: false, token)
                .ConfigureAwait(false);

            // TickCore intentionally logs recoverable errors. Verify durable
            // ownership under the same cross-process journal lease before
            // reporting ANY success, including when another host was busy.
            int remaining;
            bool learningRepairPending;
            string leasePath = JournalPath + ".lease";
            try
            {
                using var lease = new FileStream(leasePath, FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
                ReloadJournalUnderLease();
                if (!_journalHealthy)
                    throw new InvalidDataException(
                        "Záznam obnovení aplikací nelze bezpečně přečíst.");
                remaining = _owned.Count;
                learningRepairPending = _learningRepairPending;
            }
            catch (IOException ex)
            {
                throw new IOException(
                    "Záznam obnovy aplikací právě používá jiná instance nebo není dostupný.", ex);
            }
            if (remaining == 0) return;
            if (remaining >= priorOwners && !learningRepairPending)
                throw new InvalidOperationException(
                    $"Obnova aplikací není úplná: zbývá {remaining} spravovaných položek. " +
                    "Záznam byl zachován pro další pokus.");
            priorOwners = remaining;
        }
        throw new InvalidOperationException(
            $"Obnova aplikací nedokončena v bezpečném limitu. " +
            $"Zbývá {_owned.Count} spravovaných položek.");
    }
}
