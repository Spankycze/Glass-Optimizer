using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{
    internal static bool RunAiPreferenceSnapshotSmoke()
    {
        var now = new DateTime(2026, 10, 22, 18, 0, 0, DateTimeKind.Utc);
        var protectedApp = new UserFeatureProfile(
            new[] { "bg:spotify:keep" }, now);
        var unusedApp = new UserFeatureProfile(
            new[] { "bg:spotify:unused" }, now);
        var conflictingApp = new UserFeatureProfile(
            new[] { "BG:SPOTIFY:UNUSED", "bg:spotify:keep" }, now);
        var damagedApp = protectedApp with { IsUntrusted = true };
        return !NeedsStartupScoring(includeDormant: true) &&
            NeedsStartupScoring(includeDormant: false) &&
            HasExactAiInventoryScope() &&
            RunAiObservedIndexSmoke() &&
            RunUiProjectionParitySmoke() &&
            RunUiPreAllocationFilterParitySmoke() &&
            RunStartupSearchSpanParitySmoke() &&
            RunUiStartupSinglePassParitySmoke() &&
            RunFreshStartupBatchAdmissionSmoke() &&
            RunManualBackgroundActionsParitySmoke() &&
            RunPreferenceBitmaskParitySmoke() &&
            RunCanonicalPreferenceWriteSkipSmoke() &&
            RunPreferenceProjectionIdentitySmoke() &&
            AiRecoveryProcesses.TryGetValue("DISCORD", out var discordProcesses) &&
            discordProcesses.Contains("Discord", StringComparer.OrdinalIgnoreCase) &&
            !AiRecoveryProcesses.ContainsKey("widgets") &&
            !AiRecoveryProcesses.ContainsKey("onedrive") &&
            ReferenceEquals(ResolveProfile(protectedApp), protectedApp) &&
            GetPreference(ResolveProfile(protectedApp), "spotify") ==
                BackgroundAppPreference.Keep &&
            GetPreference(ResolveProfile(unusedApp), "spotify") ==
                BackgroundAppPreference.Unused &&
            GetPreference(ResolveProfile(unusedApp), "discord") ==
                BackgroundAppPreference.Unknown &&
            GetPreference(conflictingApp, "SPOTIFY") ==
                BackgroundAppPreference.Keep &&
            GetPreference(damagedApp, "spotify") ==
                BackgroundAppPreference.Unknown &&
            GetPreference(protectedApp, "nonexistent-key") ==
                BackgroundAppPreference.Unknown &&
            DefinitionsByKey.TryGetValue("SPOTIFY", out Def? spotify) &&
            spotify.KeepPreferenceKey == "bg:spotify:keep" &&
            spotify.UnusedPreferenceKey == "bg:spotify:unused" &&
            GetPreference(protectedApp, spotify) ==
                BackgroundAppPreference.Keep;
    }

    private static BackgroundActivityState[] ReadCore(
        IReadOnlyList<StartupEntry> startup,
        CancellationToken token, bool includeDormant = false,
        UserFeatureProfile? profileSnapshot = null)
    {
        var profile = ResolveProfile(profileSnapshot);
        ulong preferenceFlags = ReadPreferenceFlags(profile);
        var definitions = includeDormant ? AiDefinitions : Definitions;
        // Both inventories use an exact fixed-size array. The user-facing
        // projection compacts and stable-sorts that same buffer in place,
        // instead of creating a List plus LINQ Where/OrderBy/ThenBy arrays.
        BackgroundActivityState[] result = new BackgroundActivityState[
            definitions.Length + (includeDormant ? 1 : 0)];
        int resultIndex = 0;
        // Automatic decisions only enumerate process names that can actually
        // be managed by AI. UI still captures every configured process.
        var processMetrics = BackgroundProcessSnapshotService.Capture(
            includeDormant ? AiProcessNames : RelevantProcessNames, token,
            readResourceCounters: BackgroundProcessSnapshotService
                .ShouldReadResourceCounters(includeDormant));
        // The normal UI needs full startup scoring; AI presence snapshots
        // do not. Process each startup row ONCE, retaining only two tiny
        // per-definition counters on the stack. The previous approach kept
        // one joined search string per startup row alive through 17 complete
        // passes over that array. No token, field or source matching rules
        // change, including matches spanning adjacent joined fields.
        Span<int> startupTotalCounts = stackalloc int[definitions.Length];
        Span<int> startupEnabledCounts = stackalloc int[definitions.Length];
        if (NeedsStartupScoring(includeDormant))
            CountStartupMatches(startup, definitions,
                startupTotalCounts, startupEnabledCounts, token);
        else
        {
            // stackalloc is not guaranteed to contain zeroes. AI does
            // not scan startup entries, so explicitly reset its counters.
            startupTotalCounts.Clear();
            startupEnabledCounts.Clear();
        }

        for (int defIndex = 0; defIndex < definitions.Length; defIndex++)
        {
            token.ThrowIfCancellationRequested();
            Def def = definitions[defIndex];
            int count = 0;
            long workingSet = 0;
            double cpuSeconds = 0;

            foreach (string processName in def.Processes)
            {
                if (processMetrics.TryGetValue(processName, out BackgroundProcessStats stats))
                {
                    count += stats.Count;
                    workingSet += stats.WorkingSetBytes;
                    cpuSeconds += stats.CpuSeconds;
                }
            }

            int totalStartupMatches = startupTotalCounts[defIndex];
            int enabledStartupMatches = startupEnabledCounts[defIndex];
            BackgroundAppPreference effectivePreference =
                GetPreference(preferenceFlags, def);
            // UI never displays fully dormant/unknown entries. Exclude
            // them BEFORE allocating a record; AI deliberately keeps all
            // fixed indexed rows for its absence/presence decisions.
            if (!includeDormant && count == 0 &&
                totalStartupMatches == 0 &&
                effectivePreference == BackgroundAppPreference.Unknown)
                continue;
            result[resultIndex++] = new BackgroundActivityState(
                def.Key,
                def.Label,
                def.Processes,
                count,
                workingSet / 1048576d,
                cpuSeconds,
                effectivePreference,
                enabledStartupMatches,
                totalStartupMatches);
        }

        if (includeDormant)
        {
            // Internal AI-only presence row; never added to the UI or the
            // list of apps allowed to be automatically disabled. No List
            // capacity growth or final ToArray copy in this hot path.
            return result;
        }
        return ProjectUiStatesStable(result, resultIndex);
    }

    // This runs only for the UI, not the AI background scanner. Joined
    // fields are identical to the former cache; they are just short-lived
    // per startup instead of retained in an O(startupCount) string array.
    // Buffers are stack-backed and fixed to the 17 known definitions.
    private static void CountStartupMatches(
        IReadOnlyList<StartupEntry> startup,
        IReadOnlyList<Def> definitions,
        Span<int> totals, Span<int> enabled,
        CancellationToken token)
    {
        // The caller supplies stack memory with unspecified initial bytes.
        // Never interpret stale stack contents as actual startup evidence.
        totals.Clear();
        enabled.Clear();
        // Allocate stack scratch ONCE for the whole inventory, not once
        // per iteration (which could exhaust the stack on large lists).
        Span<char> scratch = stackalloc char[
            BackgroundStartupSearchPolicy.ScratchCharacters];
        for (int i = 0; i < startup.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            StartupEntry item = startup[i];
            ReadOnlySpan<char> combined =
                BackgroundStartupSearchPolicy.FormatInto(
                    item.Name, item.Command, item.FilePath, item.Publisher,
                    scratch);
            // Exact, non-truncated fallback for unusually long commands.
            string? longText = combined.IsEmpty
                ? BackgroundStartupSearchPolicy.BuildSearchText(
                    item.Name, item.Command, item.FilePath, item.Publisher)
                : null;
            for (int j = 0; j < definitions.Count; j++)
            {
                if (!BackgroundStartupSearchPolicy.MatchesText(
                        longText is null ? combined : longText.AsSpan(),
                        definitions[j].MatchTokens))
                    continue;
                totals[j]++;
                if (item.Enabled) enabled[j]++;
            }
        }
    }

    // Only 17 fixed UI definitions can enter this function. Compact the
    // same array in place and stable-insertion-sort it, retaining EXACT
    // LINQ Where/OrderByDescending/ThenBy semantics and original ties.
    // O(17^2) comparisons have a fixed small bound; no transient LINQ
    // iterator/sort buffers, no List, and no extra output array when every
    // application is visible. A shorter result is resized once.
    internal static BackgroundActivityState[] ProjectUiStatesStable(
        BackgroundActivityState[] candidates) =>
        ProjectUiStatesStable(candidates, candidates.Length);

    // The used prefix can be shorter than buffer capacity because fully
    // hidden UI rows were not instantiated in the first place.
    private static BackgroundActivityState[] ProjectUiStatesStable(
        BackgroundActivityState[] candidates, int usedCount)
    {
        int count = 0;
        StringComparer labelComparer = StringComparer.CurrentCultureIgnoreCase;
        for (int sourceIndex = 0; sourceIndex < usedCount; sourceIndex++)
        {
            BackgroundActivityState candidate = candidates[sourceIndex];
            if (candidate.ProcessCount == 0 &&
                candidate.TotalStartupMatches == 0 &&
                candidate.Preference == BackgroundAppPreference.Unknown)
                continue;
            int insert = count;
            while (insert > 0)
            {
                BackgroundActivityState previous = candidates[insert - 1];
                int byMemory = previous.WorkingSetMb.CompareTo(candidate.WorkingSetMb);
                if (byMemory > 0 ||
                    (byMemory == 0 &&
                     labelComparer.Compare(previous.Label, candidate.Label) <= 0))
                    break;
                candidates[insert] = previous;
                insert--;
            }
            candidates[insert] = candidate;
            count++;
        }
        if (count != candidates.Length)
            Array.Resize(ref candidates, count);
        return candidates;
    }

    private static bool MatchesStartup(StartupEntry item, Def def) =>
        BackgroundStartupSearchPolicy.MatchesFields(
            item.Name, item.Command, item.FilePath, item.Publisher,
            def.MatchTokens);

    // Fast path for the fixed process definitions, including the full UI
    // and the AI-only candidate subset. These immutable keys avoid two
    // interpolated string allocations per state in repeated inventories.
    private static BackgroundAppPreference GetPreference(UserFeatureProfile profile, Def def)
    {
        if (profile.Keeps(def.KeepPreferenceKey)) return BackgroundAppPreference.Keep;
        if (profile.Keeps(def.UnusedPreferenceKey)) return BackgroundAppPreference.Unused;
        return BackgroundAppPreference.Unknown;
    }

    private static BackgroundAppPreference GetPreference(UserFeatureProfile profile, string key)
    {
        // User-facing preferences may arrive by an arbitrary key; retain
        // the existing behavior for unknown identifiers.
        if (DefinitionsByKey.TryGetValue(key, out Def? def))
            return GetPreference(profile, def);
        if (profile.Keeps(PreferenceKey(key, true))) return BackgroundAppPreference.Keep;
        if (profile.Keeps(PreferenceKey(key, false))) return BackgroundAppPreference.Unused;
        return BackgroundAppPreference.Unknown;
    }
}
