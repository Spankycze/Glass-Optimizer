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
    // The APPLY path must use the same fail-closed inventory admission
    // as explicit duplicate cleanup. Otherwise a failed /getactivescheme
    // suppresses rollback, and a failed /list can create redundant plans.
    internal static PerformanceApplyPreflight BuildPerformanceApplyPreflight(
        bool activeReadSucceeded, string? activeOutput,
        bool listReadSucceeded, string? listOutput)
    {
        DuplicatePowerPlanCleanupPlan plan = BuildDuplicatePowerPlanCleanupPlan(
            activeReadSucceeded, activeOutput, listReadSucceeded, listOutput);
        var candidates = new List<string>();
        if (plan.KeepGuid is not null) candidates.Add(plan.KeepGuid);
        candidates.AddRange(plan.DeleteGuids);
        return new PerformanceApplyPreflight(plan.ActiveGuid, candidates.ToArray());
    }

    // Always compare the actual active GUID and successful command exit,
    // never a substring that could also occur in diagnostics or old text.
    internal static void EnsureAppliedPowerSchemeReadback(
        string intendedGuid, bool readSucceeded, string? output)
    {
        EnsureAppliedPowerScheme(intendedGuid, RequireActiveSchemeGuid(readSucceeded, output));
    }

    internal static void EnsureAppliedPowerScheme(string intendedGuid, Guid actualGuid)
    {
        if (!Guid.TryParse(intendedGuid, out Guid expected) ||
            expected == Guid.Empty ||
            actualGuid != expected)
            throw new InvalidOperationException(
                "Read-back nepotvrdil aktivaci očekávaného power plánu.");
    }

    // Answers false only when the native core cannot read the active scheme, so the
    // caller still verifies through powercfg. A readable but different scheme throws.
    internal static bool TryEnsureAppliedPowerSchemeReadbackNative(string intendedGuid)
    {
        if (!RustNativeCore.TryGetActivePowerScheme(out Guid actual)) return false;
        EnsureAppliedPowerScheme(intendedGuid, actual);
        return true;
    }

    private static async Task<bool> WaitForAppliedPowerSchemeReadbackNativeAsync(
        string intendedGuid, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryEnsureAppliedPowerSchemeReadbackNative(intendedGuid)) return true;
        // Preserve the former 450 ms grace only when the first read has no verdict.
        for (int i = 0; i < 18; i++)
        {
            await Task.Delay(25, token).ConfigureAwait(false);
            if (TryEnsureAppliedPowerSchemeReadbackNative(intendedGuid)) return true;
        }
        return false;
    }

    private static bool TryParsePowerSchemeInventoryRow(
        string line, out Guid scheme, out string label)
    {
        scheme = Guid.Empty;
        label = string.Empty;
        // Powercfg /list has a localized prefix containing GUID, one scheme
        // identifier, and a parenthesized display name; "*" marks the active
        // scheme. Reject extra GUIDs, partial names and unrelated log lines.
        Match row = PowerSchemeInventoryRowRegex().Match(line);
        if (!row.Success ||
            !Guid.TryParseExact(row.Groups["id"].Value, "D", out scheme) ||
            scheme == Guid.Empty ||
            PowerPlanGuidRegex().IsMatch(row.Groups["name"].Value))
            return false;
        label = row.Groups["name"].Value.Trim();
        return label.Length > 0;
    }

    private static Guid RequireActiveSchemeGuid(bool succeeded, string? output)
    {
        if (!succeeded)
            throw new InvalidOperationException(
                "Nelze ověřit aktivní napájecí plán; čištění duplicit bylo zablokováno.");
        // Fail closed when stdout/stderr contains contradictory GUIDs. A first-match
        // parser could otherwise treat an unrelated diagnostic as the active plan.
        Guid[] parsed = PowerPlanGuidRegex().Matches(output ?? "")
            .Select(match => Guid.TryParseExact(match.Value, "D", out Guid value)
                ? value : Guid.Empty)
            .Distinct().ToArray();
        if (parsed.Length != 1 || parsed[0] == Guid.Empty)
            throw new InvalidOperationException(
                "Nelze jednoznačně určit aktivní napájecí plán; mazání duplicit bylo zablokováno.");
        return parsed[0];
    }

    internal static DuplicatePowerPlanCleanupPlan BuildDuplicatePowerPlanCleanupPlan(
        bool activeReadSucceeded, string? activeOutput,
        bool listReadSucceeded, string? listOutput)
    {
        Guid active = RequireActiveSchemeGuid(activeReadSucceeded, activeOutput);
        if (!listReadSucceeded)
            throw new InvalidOperationException(
                "Nelze ověřit úplný seznam napájecích plánů; čištění duplicit bylo zablokováno.");
        // A successful command can still return incomplete or unrelated
        // output. The active scheme must appear in the inventory before
        // any candidate is considered safe to delete.
        // Parse only complete powercfg inventory rows, never GUIDs embedded in
        // diagnostics or a different scheme's descriptive text. The prefix
        // contains "GUID" on localized Windows; the active "*" suffix is valid.
        var guids = new List<string>();
        bool activeListed = false;
        foreach (string line in (listOutput ?? "").Split(
                     LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParsePowerSchemeInventoryRow(line, out Guid candidate, out string label))
                continue;
            if (candidate == active) activeListed = true;
            if (candidate == Guid.Empty ||
                !string.Equals(label, PerformancePlanName, StringComparison.OrdinalIgnoreCase))
                continue;
            string candidateGuid = candidate.ToString("D");
            if (!guids.Contains(candidateGuid, StringComparer.OrdinalIgnoreCase))
                guids.Add(candidateGuid);
        }
        if (!activeListed)
            throw new InvalidOperationException(
                "Seznam napájecích plánů neobsahuje aktivní GUID; čištění duplicit bylo zablokováno.");

        return ComposeCleanupPlan(active, guids);
    }

    // One composition for both inventories, so the native preflight cannot drift
    // from the tool's keep and delete selection.
    private static DuplicatePowerPlanCleanupPlan ComposeCleanupPlan(Guid active, List<string> guids)
    {
        string activeGuid = active.ToString("D");
        string? keep = guids.FirstOrDefault(g =>
                           string.Equals(g, activeGuid, StringComparison.OrdinalIgnoreCase))
                       ?? guids.FirstOrDefault();
        string[] deletions = guids.Where(g =>
            !string.Equals(g, keep, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(g, activeGuid, StringComparison.OrdinalIgnoreCase)).ToArray();
        return new DuplicatePowerPlanCleanupPlan(activeGuid, keep, deletions);
    }

    // PowerEnumerate(ACCESS_SCHEME) with PowerReadFriendlyName is the inventory that
    // powercfg /list prints, and the active marker is the scheme the OS reports rather
    // than a localized asterisk. Null means the core cannot answer or sees an ambiguous
    // active scheme, which leaves the fail-closed tool path in charge.
    internal static DuplicatePowerPlanCleanupPlan? TryBuildDuplicatePowerPlanCleanupPlanNative()
    {
        IReadOnlyList<(Guid Guid, bool Active, string Name)>? schemes =
            RustNativeCore.TryGetPowerSchemeSnapshot();
        if (schemes is null || schemes.Count == 0) return null;

        Guid[] active = schemes
            .Where(s => s.Active && s.Guid != Guid.Empty)
            .Select(s => s.Guid)
            .Distinct()
            .ToArray();
        if (active.Length != 1) return null;

        var guids = new List<string>();
        foreach ((Guid scheme, _, string name) in schemes)
        {
            if (scheme == Guid.Empty ||
                !string.Equals(name, PerformancePlanName, StringComparison.OrdinalIgnoreCase))
                continue;
            string candidateGuid = scheme.ToString("D");
            if (!guids.Contains(candidateGuid, StringComparer.OrdinalIgnoreCase))
                guids.Add(candidateGuid);
        }
        return ComposeCleanupPlan(active[0], guids);
    }

    internal static PerformanceApplyPreflight? TryBuildPerformanceApplyPreflightNative()
    {
        DuplicatePowerPlanCleanupPlan? plan = TryBuildDuplicatePowerPlanCleanupPlanNative();
        if (plan is null) return null;
        var candidates = new List<string>();
        if (plan.KeepGuid is not null) candidates.Add(plan.KeepGuid);
        candidates.AddRange(plan.DeleteGuids);
        return new PerformanceApplyPreflight(plan.ActiveGuid, candidates.ToArray());
    }

    // Revalidate immediately before EACH privileged /delete. This narrows
    // the race where someone changes the active power plan after /list.
    // No check can make a separate powercfg subprocess fully atomic.
    internal static void EnsureDuplicatePowerPlanDeletionStillSafe(
        DuplicatePowerPlanCleanupPlan plan, string candidateGuid,
        bool activeReadSucceeded, string? activeOutput)
    {
        ArgumentNullException.ThrowIfNull(plan);
        EnsureDuplicatePowerPlanDeletionStillSafe(plan, candidateGuid,
            RequireActiveSchemeGuid(activeReadSucceeded, activeOutput));
    }
}
