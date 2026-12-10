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
    // Revalidation only needs the active scheme, which the core reads straight from
    // the power manager. A false answer means that read was unavailable, so the
    // caller still verifies through powercfg output.
    internal static bool TryEnsureDuplicatePowerPlanDeletionStillSafeNative(
        DuplicatePowerPlanCleanupPlan plan, string candidateGuid)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!RustNativeCore.TryGetActivePowerScheme(out Guid currentActive)) return false;
        EnsureDuplicatePowerPlanDeletionStillSafe(plan, candidateGuid, currentActive);
        return true;
    }

    private static void EnsureDuplicatePowerPlanDeletionStillSafe(
        DuplicatePowerPlanCleanupPlan plan, string candidateGuid, Guid currentActive)
    {
        if (!Guid.TryParse(candidateGuid, out Guid candidate) ||
            !Guid.TryParse(plan.ActiveGuid, out Guid originalActive) ||
            candidate == Guid.Empty ||
            currentActive != originalActive ||
            currentActive == candidate ||
            !plan.DeleteGuids.Contains(candidate.ToString("D"),
                StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Aktivní plán se změnil nebo nelze bezpečně ověřit mazací cíl; " +
                "čištění duplicit bylo přerušeno.");
    }

    // Compiled release smoke exercises the same commit orchestration with
    // in-memory delegates only; never creates/executes Scheduler tasks or
    // launches actual powercfg.exe.
    internal static bool RunPerformanceGuardCommit205Smoke()
    {
        const string target = "11111111-2222-3333-4444-555555555555";
        const string stale = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        var steps = new List<string>();
        Task<int> completed = EnsureGuardThenCleanupPerformanceDuplicatesAsync(
            target, new[] { target, stale },
            (guid, _) => { steps.Add("guard:" + guid); return Task.CompletedTask; },
            _ =>
            {
                steps.Add("read");
                return Task.FromResult((true, "Power Scheme GUID: " + target));
            },
            // Synthetic GUIDs are not the live scheme, so the smoke answers
            // "core cannot tell" and stays on the in-memory tool delegate.
            (_, _) => false,
            (guid, _) =>
            {
                steps.Add("remove:" + guid);
                return Task.FromResult(true);
            },
            _ => steps.Add("failure"),
            () => steps.Add("committed"), CancellationToken.None);
        // Only inspect completion of synthetic in-memory operations.
        // Never synchronously wait for unfinished work.
        return completed.IsCompletedSuccessfully &&
               steps.SequenceEqual(new[]
        {
            "guard:" + target, "committed", "read", "remove:" + stale
        });
    }

    // Pure fixture runs through the exact admission/read-back used by APPLY.
    // No real powercfg, registry, schedule, process or power-plan changes.
    internal static bool RunPerformanceApplyPreflight204Smoke()
    {
        const string a = "11111111-2222-3333-4444-555555555555";
        const string b = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        const string c = "99999999-8888-7777-6666-555555555555";
        string listing = "Power Scheme GUID: " + c + " (Balanced)\n" +
            "Power Scheme GUID: " + a + " (Spankyho Performance)\n" +
            "Power Scheme GUID: " + b + " (Spankyho Performance)";
        bool failedActiveBlocked = false, failedListBlocked = false;
        bool wrongActivationBlocked = false;
        try { _ = BuildPerformanceApplyPreflight(false, "x", true, listing); }
        catch (InvalidOperationException) { failedActiveBlocked = true; }
        try { _ = BuildPerformanceApplyPreflight(true, c, false, listing); }
        catch (InvalidOperationException) { failedListBlocked = true; }
        try { EnsureAppliedPowerSchemeReadback(a, true, "Power Scheme GUID: " + b); }
        catch (InvalidOperationException) { wrongActivationBlocked = true; }
        var preflight = BuildPerformanceApplyPreflight(true, c, true, listing);
        EnsureAppliedPowerSchemeReadback(a, true, "Power Scheme GUID: " + a);
        return failedActiveBlocked && failedListBlocked && wrongActivationBlocked &&
               preflight.ActiveGuid == c && preflight.ReusableGuids.Length == 2 &&
               preflight.ReusableGuids[0] == a && preflight.ReusableGuids[1] == b;
    }

    // In-memory release service smoke. Never launches powercfg or mutates OS.
    internal static bool RunDuplicatePowerPlanPreflight203Smoke()
    {
        const string a = "11111111-2222-3333-4444-555555555555";
        const string b = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
        bool invalidBlocked = false, failedBlocked = false;
        try { _ = BuildDuplicatePowerPlanCleanupPlan(true, "no guid", true, ""); }
        catch (InvalidOperationException) { invalidBlocked = true; }
        try { _ = BuildDuplicatePowerPlanCleanupPlan(false, a, true, ""); }
        catch (InvalidOperationException) { failedBlocked = true; }
        var plan = BuildDuplicatePowerPlanCleanupPlan(
            true, "Power Scheme GUID: " + a, true,
            "Power Scheme GUID: " + a + " (Spankyho Performance)\n" +
            "Power Scheme GUID: " + b + " (Spankyho Performance)");
        bool changedActiveBlocked = false;
        try
        {
            EnsureDuplicatePowerPlanDeletionStillSafe(
                plan, b, true, "Power Scheme GUID: " + b);
        }
        catch (InvalidOperationException) { changedActiveBlocked = true; }
        EnsureDuplicatePowerPlanDeletionStillSafe(
            plan, b, true, "Power Scheme GUID: " + a);
        return invalidBlocked && failedBlocked && changedActiveBlocked &&
               plan.ActiveGuid == a && plan.KeepGuid == a &&
               plan.DeleteGuids.Length == 1 && plan.DeleteGuids[0] == b;
    }


}
