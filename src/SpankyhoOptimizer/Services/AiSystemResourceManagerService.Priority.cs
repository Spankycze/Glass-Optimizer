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
    public static async Task RestoreAllNowAsync(CancellationToken token = default)
    {
        await RestoreAllNowAsyncPhase(token);
    }

    public static int ResetLearnedProtection()
    {
        var service = new AiSystemResourceManagerService();
        if (!service._journalLoadHealthy || service._recoverInterruptedTrials)
            throw new InvalidOperationException(
                "Naučené blokace nelze bezpečně změnit: záznam AI není čitelný nebo čeká na obnovu.");
        int changed = 0;
        foreach (var pair in service._items.ToArray())
        {
            AiSystemRuntimeItemState state = pair.Value;
            if (state.Rollbacks < 2 && state.FailedBenefitTrials == 0 &&
                !state.BlockedReason.Contains("learned protection", StringComparison.OrdinalIgnoreCase))
                continue;

            service._items[pair.Key] = state with
            {
                Rollbacks = 0,
                FailedBenefitTrials = 0,
                BlockedReason = string.Empty,
                CooldownUntilUtc = null,
                ObservationSinceUtc = null,
                LastAction = "learned protection reset",
                LastChangedUtc = DateTime.UtcNow
            };
            changed++;
        }

        if (changed > 0)
        {
            // Only report a reset after its checkpoint reached disk. An
            // interrupted write leaves the previous protection authoritative.
            if (!service.PersistItems())
                throw new IOException(
                    "Zrušení naučených blokací nebylo potvrzeno uloženým záznamem; původní ochrana musí být ověřena.");
            AppendAction("system", "learned-protection", "reset", $"{changed} položek");
        }
        return changed;
    }

    // Shared, read-only admission predicate; actual imports still require
    // a healthy ownership journal and durable write with all safety gates.
    internal static bool IsCloudCandidateAllowed(string kind, string id) =>
        kind.Equals("service", StringComparison.OrdinalIgnoreCase)
            ? AutomaticServiceCandidates.Contains(id) && !IsCriticalService(id)
            : kind.Equals("task", StringComparison.OrdinalIgnoreCase)
                ? AutomaticTaskCandidates.Contains(id)
                : kind.Equals("driver", StringComparison.OrdinalIgnoreCase) &&
                  AutomaticDriverCandidates.Contains(id);

    public static int ImportCloudMemory(IEnumerable<AiSystemRuntimeItemState> cloudItems)
    {
        var service = new AiSystemResourceManagerService();
        if (!service._journalLoadHealthy || service._recoverInterruptedTrials ||
            AiPendingTrialSelectionPolicy.HasInterruptedOrPendingJournal(
                service._items.Values) ||
            service._items.Values.Any(x => x.Managed || x.Sleeping))
            return 0;
        int imported = 0;
        DateTime importedAt = DateTime.UtcNow;

        foreach (AiSystemRuntimeItemState row in cloudItems)
        {
            bool allowed = IsCloudCandidateAllowed(row.Kind, row.Id);
            if (!allowed) continue;

            string key = Key(row.Kind, row.Id);
            service._items.TryGetValue(key, out AiSystemRuntimeItemState? local);
            AiSystemRuntimeItemState? merged =
                AiCloudProfilePolicy.MergeLearnedProtection(local, row, importedAt);
            if (merged is null)
                continue;
            service._items[key] = merged;
            imported++;
        }

        // Do not report successful cloud learning unless the protected local
        // journal has actually reached disk. Never overwrite an active trial.
        return imported > 0 && service.PersistItems() ? imported : 0;
    }
}
