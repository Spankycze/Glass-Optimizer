using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public enum BackgroundAppPreference
{
    Unknown,
    Keep,
    Unused
}

public sealed record BackgroundActivityState(
    string Key,
    string Label,
    string[] ProcessNames,
    int ProcessCount,
    double WorkingSetMb,
    double CpuSeconds,
    BackgroundAppPreference Preference,
    int EnabledStartupMatches,
    int TotalStartupMatches);

public static partial class BackgroundActivityService
{
    private sealed record Def(string Key, string Label, string[] Processes, string[] MatchTokens)
    {
        // Cache the preference tokens once per process definition instead
        // of constructing two strings for each app on every AI/UI scan.
        internal string KeepPreferenceKey { get; } = $"bg:{Key}:keep";
        internal string UnusedPreferenceKey { get; } = $"bg:{Key}:unused";
        // Fixed index assigned only once in the type initializer, reused by
        // both UI and the AI subset (whose Def objects are shared).
        internal int PreferenceSlot { get; set; }
    }

    private static readonly Def[] Definitions =
    {
        new("onedrive", "OneDrive", new[] { "OneDrive" }, new[] { "onedrive" }),
        new("phone-link", "Phone Link", new[] { "PhoneExperienceHost", "YourPhone" }, new[] { "phoneexperience", "yourphone", "phone link" }),
        new("widgets", "Windows Widgets", new[] { "Widgets", "WidgetService" }, new[] { "widgets", "widgetservice" }),
        new("copilot", "Copilot", new[] { "Copilot" }, new[] { "copilot" }),
        new("teams", "Microsoft Teams", new[] { "ms-teams", "Teams" }, new[] { "ms-teams", "teams" }),
        new("discord", "Discord", new[] { "Discord" }, new[] { "discord" }),
        new("xbox", "Xbox app", new[] { "XboxPcApp" }, new[] { "xboxpcapp", "xbox app" }),
        new("spotify", "Spotify", new[] { "Spotify" }, new[] { "spotify" }),
        new("slack", "Slack", new[] { "slack" }, new[] { "slack.exe", "slack" }),
        new("zoom", "Zoom", new[] { "Zoom", "ZoomWorkplace" }, new[] { "zoom.exe", "zoom workplace" })
    };

    static BackgroundActivityService()
    {
        for (int i = 0; i < Definitions.Length; i++)
            Definitions[i].PreferenceSlot = i;
    }

    // Immutable feature-token-to-bit index shared by UI and AI snapshots.
    // Keep always takes precedence over Unused, regardless of source order.
    // All 17 definitions fit in two disjoint halves of one ulong.
    private static readonly Dictionary<string, ulong> PreferenceTokenBits =
        BuildPreferenceTokenBits();

    private static Dictionary<string, ulong> BuildPreferenceTokenBits()
    {
        var result = new Dictionary<string, ulong>(
            Definitions.Length * 2, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Definitions.Length; i++)
        {
            result.Add(Definitions[i].KeepPreferenceKey, 1UL << i);
            result.Add(Definitions[i].UnusedPreferenceKey,
                1UL << (i + Definitions.Length));
        }
        return result;
    }

    // Trust and individual preferences are computed for this scan only.
    // Never cache flags across profile changes or turn untrusted settings
    // into a trusted empty policy.
    private static ulong ReadPreferenceFlags(UserFeatureProfile profile)
    {
        if (profile.IsUntrusted || profile.KeepFeatures is null)
            return 0;
        ulong flags = 0;
        foreach (string? key in profile.KeepFeatures)
            if (key is not null &&
                PreferenceTokenBits.TryGetValue(key, out ulong bit))
                flags |= bit;
        return flags;
    }

    private static BackgroundAppPreference GetPreference(
        ulong flags, Def definition)
    {
        int slot = definition.PreferenceSlot;
        if (RustNativeCore.TryGetBgPreferenceFromFlags(flags, slot, Definitions.Length, out var nativePref))
            return nativePref;
        if ((flags & (1UL << slot)) != 0)
            return BackgroundAppPreference.Keep;
        return (flags & (1UL << (slot + Definitions.Length))) != 0
            ? BackgroundAppPreference.Unused
            : BackgroundAppPreference.Unknown;
    }

    private static BackgroundAppPreference GetPreference(
        ulong flags, UserFeatureProfile profile, string key) =>
        DefinitionsByKey.TryGetValue(key, out Def? definition)
            ? GetPreference(flags, definition)
            : GetPreference(profile, key);

    // Fixed process names across refreshes: construct membership index once.
    private static readonly HashSet<string> RelevantProcessNames = new(
        Definitions.SelectMany(x => x.Processes), StringComparer.OrdinalIgnoreCase);
    // The AI owns only these third-party candidates. Do not inspect Windows
    // Widgets/Copilot/OneDrive/Phone Link/Xbox or other UI-only definitions
    // while making an automatic decision. UI continues using Definitions.
    private static readonly Def[] AiDefinitions = Definitions.Where(x =>
        AiThirdPartyIdlePolicy.AppKeys.Contains(x.Key,
            StringComparer.OrdinalIgnoreCase)).ToArray();
    private static readonly HashSet<string> AiProcessNames = new(
        AiDefinitions.SelectMany(x => x.Processes), StringComparer.OrdinalIgnoreCase);
    // Urgent owned-resource restoration checks happen every 10 seconds.
    // Resolve its trusted app key directly without scanning all definitions
    // with LINQ on every check. This table is immutable after startup.
    private static readonly Dictionary<string, string[]> AiRecoveryProcesses =
        AiDefinitions.ToDictionary(x => x.Key, x => x.Processes,
            StringComparer.OrdinalIgnoreCase);
    // UI preference read-back and startup identity checks also reuse the
    // same fixed definition index, rather than scanning every Def for a key.
    private static readonly Dictionary<string, Def> DefinitionsByKey =
        Definitions.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
    // The AI snapshot is always a fixed-order array. Build its key-to-slot
    // lookup only once, instead of allocating and hashing a second transient
    // dictionary after every native process inventory.
    private static readonly Dictionary<string, int> AiStateIndices =
        AiDefinitions.Select((definition, index) => (definition.Key, index))
            .ToDictionary(x => x.Key, x => x.index,
                StringComparer.OrdinalIgnoreCase);

    // Reuse the already-built fixed AI inventory index for the urgent
    // 10-second owner recovery bitset; no second dictionary or linear
    // 12-key scan on every owner probe. Firefox only represents its
    // optional browser-choice task and remains outside the AI app list.
    internal static int GetAiRecoveryProbeIndex(string key) =>
        AiStateIndices.TryGetValue(key, out int index) ? index : -1;

    // A startup executable admission must compare the *canonical* managed
    // app identity. Reuse the existing case-insensitive static index rather
    // than allocating app.ToLowerInvariant() on each native HKCU Run row.
    // Firefox is a PRESENCE-only slot and must never become an admissible
    // startup target. Return the existing static definition key, not a copy.
    internal static string? GetAiCanonicalManagedKey(string key)
    {
        int index = GetAiRecoveryProbeIndex(key);
        return index >= 0 && index < AiDefinitions.Length
            ? AiDefinitions[index].Key : null;
    }

    private static readonly object PreferenceMutationGate = new();

    internal readonly struct AiObservedSnapshot(IReadOnlyList<BackgroundActivityState> states)
    {
        public bool TryGetValue(string key, out BackgroundActivityState state)
        {
            int index;
            if (!AiStateIndices.TryGetValue(key, out index))
            {
                state = null!;
                return false;
            }
            if (index < states.Count &&
                states[index] is { } candidate &&
                candidate.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                state = candidate;
                return true;
            }
            // An absent, short, or unexpectedly reordered array must never
            // be mistaken for evidence that some other app is idle.
            state = null!;
            return false;
        }
    }

    internal static bool HasExactAiInventoryScope() =>
        AiRecoveryProcesses.Count == AiThirdPartyIdlePolicy.AppKeys.Length &&
        AiStateIndices.Count == AiDefinitions.Length &&
        AiThirdPartyIdlePolicy.AppKeys.All(x =>
            GetAiRecoveryProbeIndex(x) is >= 0 and < 63) &&
        GetAiRecoveryProbeIndex("FIREFOX") == -1 &&
        GetAiRecoveryProbeIndex("windows-security") == -1 &&
        DefinitionsByKey.Count == Definitions.Length &&
        AiThirdPartyIdlePolicy.AppKeys.All(x => AiRecoveryProcesses.ContainsKey(x)) &&
        AiDefinitions.Length == AiThirdPartyIdlePolicy.AppKeys.Length &&
        AiDefinitions.Select(x => x.Key).Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() == AiThirdPartyIdlePolicy.AppKeys.Length &&
        AiDefinitions.All(x => AiThirdPartyIdlePolicy.AppKeys.Contains(
            x.Key, StringComparer.OrdinalIgnoreCase)) &&
        AiProcessNames.IsSubsetOf(RelevantProcessNames) &&
        !AiProcessNames.Contains("firefox") &&
        AiProcessNames.Count == AiDefinitions.SelectMany(x => x.Processes)
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public static Task<IReadOnlyList<BackgroundActivityState>> ReadAsync(
        IReadOnlyList<StartupEntry> startup,
        CancellationToken token = default) =>
        Task.Run<IReadOnlyList<BackgroundActivityState>>(() => ReadCore(startup, token), token);

    // AI needs evidence of *absence* even for apps without a startup entry.
    // Reuses the existing single native process snapshot, not N scans.
    internal static Task<IReadOnlyList<BackgroundActivityState>> ReadForAiAsync(
        IReadOnlyList<StartupEntry> startup,
        UserFeatureProfile profile, CancellationToken token) =>
        Task.Run<IReadOnlyList<BackgroundActivityState>>(
            () => ReadCore(startup, token, includeDormant: true,
                profileSnapshot: profile), token);

    // Cheap, narrow recovery probe: check only process names of an app
    // already affected by OUR prior AI mutation. No CPU/RAM counters and
    // no full process-table scan on every FanAgent tick.
    internal static bool IsRunningForAi(string key)
    {
        return AiRecoveryProcesses.TryGetValue(key, out string[]? names) &&
            AiThirdPartyIdlePolicy.HasAnyRunningProcess(names);
    }

    public static Task SetPreferenceAsync(string key, BackgroundAppPreference preference,
        CancellationToken token = default) => Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            SetPreference(key, preference);
        }, token);


}
