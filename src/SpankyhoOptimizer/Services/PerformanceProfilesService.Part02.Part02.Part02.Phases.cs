using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    private static async Task<(bool Handled, string Result, DuplicatePowerPlanCleanupPlan Plan)> CleanupDuplicatePlanBuildPhaseAsync(CancellationToken ct)
    {
            var nativePlan = TryBuildDuplicatePowerPlanCleanupPlanNative();
            DuplicatePowerPlanCleanupPlan plan;
            if (nativePlan != null)
            {
                plan = nativePlan;
            }
            else
            {
                var active = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                // Do not read or trust a partial plan inventory when this call fails.
                if (!active.Success)
                    throw new InvalidOperationException(
                        "Nelze ověřit aktivní napájecí plán; čištění duplicit bylo zablokováno.");
                var list = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/list", TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                plan = BuildDuplicatePowerPlanCleanupPlan(
                    active.Success, active.StdOut + active.StdErr,
                    list.Success, list.StdOut + "\n" + list.StdErr);
            }
            if (plan.DeleteGuids.Length == 0)
                return (true, "Žádné duplicitní Spankyho Performance plány nebyly nalezené.", plan);
        return (false, null!, plan);
    }

    private static async Task CleanupDuplicateGuardPhaseAsync(string keep, DuplicatePowerPlanCleanupPlan plan, CancellationToken ct)
    {
            // A guard that points elsewhere must be re-pointed, and a guard that
            // vanished must come back: an upgrade can leave the plan unprotected,
            // and this is the only automatic path that runs after it. Absence is
            // drift, not an opt-out — nothing persists a "guard disabled" choice,
            // and DisableAsync deletes the tasks, so no state distinguishes the two.
            // Registering only for the ACTIVE plan: arming a boot-time activation
            // of a scheme that is not running would hijack the user's choice.
            string? guarded = await PowerPlanGuardService.TryGetConfiguredGuidAsync(ct);
            bool guardMustMove = !string.IsNullOrWhiteSpace(guarded) &&
                !string.Equals(guarded, keep, StringComparison.OrdinalIgnoreCase);
            bool guardMissing = string.IsNullOrWhiteSpace(guarded) &&
                string.Equals(keep, plan.ActiveGuid, StringComparison.OrdinalIgnoreCase);
            if (guardMustMove || guardMissing)
                await PowerPlanGuardService.EnsureAsync(keep, ct);
    }

    private static async Task<int> CleanupDuplicateDeletePhaseAsync(DuplicatePowerPlanCleanupPlan plan, CancellationToken ct)
    {
            int removed = 0;
            foreach (string guid in plan.DeleteGuids)
            {
                ct.ThrowIfCancellationRequested();
                if (!TryEnsureDuplicatePowerPlanDeletionStillSafeNative(plan, guid))
                {
                    var current = await ProcessRunner.RunAsync(
                        "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct)
                        .ConfigureAwait(false);
                    EnsureDuplicatePowerPlanDeletionStillSafe(
                        plan, guid, current.Success, current.StdOut + current.StdErr);
                }
                ct.ThrowIfCancellationRequested();
                // The power manager removes a duplicated scheme through the same
                // entry point powercfg calls. The privileged tool stays for a core
                // without the export and for a scheme this process may not remove.
                bool removedWithoutProcess = Guid.TryParse(guid, out Guid scheme) &&
                    RustNativeCore.TryDeletePowerScheme(scheme, out int deleteCode) &&
                    deleteCode == 0;
                if (removedWithoutProcess)
                {
                    removed++;
                    continue;
                }
                var del = await PrivilegedProcessRunner.RunAsync(
                    "powercfg.exe", $"/delete {guid}", TimeSpan.FromSeconds(12), ct)
                    .ConfigureAwait(false);
                if (!del.Success)
                    throw new InvalidOperationException(
                        "Nelze odstranit duplicitní power plan " + guid +
                        ": " + (del.StdErr + " " + del.StdOut).Trim());
                removed++;
            }
        return removed;
    }

    private static string CleanupDuplicateConfirmPhaseAsync(DuplicatePowerPlanCleanupPlan plan, string keep, int removed)
    {
            // Návratový kód nástroje nedokáže tvrdit, že plán zmizel:
            // PowerDeleteScheme může vrátit úspěch a ponechán zůstává i plán,
            // který správce právě používá. Bez zpětného výčtu hláška počítá
            // požadavky, ne odstranění, a věta o nezměněném aktivním plánu by
            // byla nepodložená.
            var after = RustNativeCore.TryGetPowerSchemeSnapshot();
            string confirmation;
            if (after is null)
            {
                confirmation =
                    $"Zaniklo duplicit: {removed}. Výčet po úklidu selhal, tedy nic z toho není ověřeno.";
            }
            else
            {
                var present = new HashSet<string>(
                    after.Select(x => x.Guid.ToString("D")), StringComparer.OrdinalIgnoreCase);
                var survivors = plan.DeleteGuids.Where(guid => present.Contains(guid)).ToArray();
                int confirmed = removed - survivors.Length;
                // Položky výčtu jsou hodnotové tuplice, proto se počet aktivních
                // zjišťuje délkou pole – `FirstOrDefault(...) is null` by se
                // na hodnotový typ nikdy neplatilo a maskovalo by to chybějící
                // aktivní plán.
                var activeSchemes = after.Where(x => x.Active).ToArray();
                string activeState = activeSchemes.Length != 1
                    ? $"výčet vrátil {activeSchemes.Length} aktivních plánů"
                    : string.Equals(activeSchemes[0].Guid.ToString("D"), plan.ActiveGuid,
                          StringComparison.OrdinalIgnoreCase)
                        ? "aktivní plán nebyl změněn"
                        : $"POZOR, aktivní plán je nyní {activeSchemes[0].Guid:D}";
                confirmation = survivors.Length == 0
                    ? $"Ověřeně odstraněno duplicit: {confirmed}. Zachovaný plán: {keep}. {activeState}."
                    : $"Odstraněno ověřeně {confirmed} z {removed}, stále na místě: " +
                      string.Join(", ", survivors) + $". Zachovaný plán: {keep}. {activeState}.";
            }
        return confirmation;
    }
}

