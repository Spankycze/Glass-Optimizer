using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{
    // Pure legacy-oracle parity over ALL fixed UI/AI definition slots.
    // A single scan of a potentially large preference profile must behave
    // exactly like repeated UserFeatureProfile.Keeps() calls. Keep wins over
    // Unused even if Unused occurs first; untrusted input is always Unknown.
    internal static bool RunPreferenceBitmaskParitySmoke()
    {
        if (Definitions.Length * 2 > 64 ||
            PreferenceTokenBits.Count != Definitions.Length * 2)
            return false;

        var profiles = new List<UserFeatureProfile>
        {
            new(Array.Empty<string>(), DateTime.UtcNow),
            new(new[] { "BG:SPOTIFY:UNUSED", "bg:spotify:KEEP",
                "bg:discord:unused", "misc", "bg:steam:keep" }, DateTime.UtcNow),
            new(new[] { "bg:steam:unused", "BG:STEAM:UNUSED",
                "bg:steam:KEEP", "bg:steam:unused" }, DateTime.UtcNow),
            new(Enumerable.Range(0, 1000)
                .Select(i => "unrelated:" + i).ToArray(), DateTime.UtcNow),
            new(new[] { "bg:steam:keep", "bg:widgets:unused" },
                DateTime.UtcNow) { IsUntrusted = true },
            new(null!, DateTime.UtcNow)
        };
        for (int i = 0; i < Definitions.Length; i++)
        {
            Def def = Definitions[i];
            if (def.PreferenceSlot != i ||
                !PreferenceTokenBits.TryGetValue(
                    def.KeepPreferenceKey.ToUpperInvariant(), out ulong keep) ||
                keep != 1UL << i ||
                !PreferenceTokenBits.TryGetValue(
                    def.UnusedPreferenceKey.ToUpperInvariant(), out ulong unused) ||
                unused != 1UL << (i + Definitions.Length))
                return false;
            profiles.Add(new(
                new[] { def.UnusedPreferenceKey, def.KeepPreferenceKey,
                    def.KeepPreferenceKey.ToUpperInvariant(), "misc" },
                DateTime.UtcNow));
            profiles.Add(new(
                new[] { def.UnusedPreferenceKey }, DateTime.UtcNow));
        }

        foreach (UserFeatureProfile profile in profiles)
        {
            ulong flags = ReadPreferenceFlags(profile);
            foreach (Def def in Definitions)
            {
                var expected = GetPreference(profile, def);
                if (GetPreference(flags, def) != expected ||
                    GetPreference(flags, profile, def.Key) != expected ||
                    GetPreference(flags, profile, def.Key.ToUpperInvariant()) != expected)
                    return false;
            }
            foreach (string unknown in new[] {
                "unknown-app", "firefox", "NOT-MANAGED" })
                if (GetPreference(flags, profile, unknown) !=
                    GetPreference(profile, unknown))
                    return false;
        }
        return true;
    }

    // No user profile writes in this fixture. A second click on an
    // identical canonical preference should skip the durable write, but
    // conflict/duplicate/case cleanup must still write and verify.
    internal static bool RunCanonicalPreferenceWriteSkipSmoke()
    {
        DateTime now = new(2026, 10, 23, 3, 0, 0, DateTimeKind.Utc);
        var rows = new[]
        {
            Array.Empty<string>(),
            new[] { "misc", "bg:spotify:keep", "more" },
            new[] { "bg:spotify:unused", "other" },
            new[] { "BG:SPOTIFY:KEEP", "other" },
            new[] { "bg:spotify:keep", "bg:spotify:keep" },
            new[] { "bg:spotify:unused", "bg:spotify:keep" },
            new[] { "misc", "BG:SPOTIFY:UNUSED" },
            new[] { "bg:discord:keep", "misc", "bg:steam:unused" }
        };
        foreach (string[] features in rows)
        foreach (var preference in new[]
        {
            BackgroundAppPreference.Keep,
            BackgroundAppPreference.Unused,
            BackgroundAppPreference.Unknown
        })
        {
            var profile = new UserFeatureProfile(features, now);
            string[] updated = ReplacePreferenceKeys(features, "spotify", preference);
            bool sameCanonical = features.AsSpan().SequenceEqual(updated) &&
                GetPreference(profile, "spotify") == preference;
            if (IsCanonicalPreferenceNoOp(profile, updated,
                    "spotify", preference) != sameCanonical)
                return false;
            if (IsCanonicalPreferenceNoOp(
                    profile with { IsUntrusted = true },
                    updated, "spotify", preference))
                return false;
        }
        var keep = new UserFeatureProfile(
            new[] { "misc", "bg:spotify:keep" }, now);
        if (!IsCanonicalPreferenceNoOp(keep,
                ReplacePreferenceKeys(keep.KeepFeatures, "spotify",
                    BackgroundAppPreference.Keep), "spotify",
                BackgroundAppPreference.Keep))
            return false;
        var conflict = new UserFeatureProfile(
            new[] { "bg:spotify:unused", "bg:spotify:keep" }, now);
        return !IsCanonicalPreferenceNoOp(conflict,
            ReplacePreferenceKeys(conflict.KeepFeatures, "spotify",
                BackgroundAppPreference.Keep), "spotify",
            BackgroundAppPreference.Keep);
    }

    // Pure record-identity + value oracle: a redraw must always return a
    // new array, clone only rows whose effective preference changed, and
    // never modify the original immutable records or the input ordering.
    internal static bool RunPreferenceProjectionIdentitySmoke()
    {
        var rows = new BackgroundActivityState[Definitions.Length + 1];
        for (int i = 0; i < rows.Length; i++)
        {
            Def def = Definitions[i % Definitions.Length];
            rows[i] = new BackgroundActivityState(
                i == rows.Length - 1 ? "not-managed" : def.Key,
                def.Label, def.Processes, i, 2.5 * i, i / 3d,
                i % 3 == 0 ? BackgroundAppPreference.Keep :
                    BackgroundAppPreference.Unknown,
                i % 2, i % 4);
        }
        DateTime at = new(2026, 10, 23, 3, 0, 0, DateTimeKind.Utc);
        var profiles = new[]
        {
            new UserFeatureProfile(Array.Empty<string>(), at),
            new UserFeatureProfile(new[] {
                "BG:SPOTIFY:KEEP", "bg:discord:unused",
                "bg:steam:keep" }, at),
            new UserFeatureProfile(new[] {
                "BG:SPOTIFY:UNUSED", "bg:spotify:keep",
                "bg:not-managed:unused" }, at)
        };
        foreach (UserFeatureProfile profile in profiles)
        {
            var expected = rows.Select(row =>
                row with { Preference = GetPreference(profile, row.Key) }).ToArray();
            var actual = ProjectCurrentPreferences(rows, profile);
            if (ReferenceEquals(rows, actual) ||
                !expected.SequenceEqual(actual))
                return false;
            for (int i = 0; i < rows.Length; i++)
            {
                bool changed = expected[i].Preference != rows[i].Preference;
                if (ReferenceEquals(actual[i], rows[i]) == changed ||
                    actual[i].Key != rows[i].Key ||
                    actual[i].WorkingSetMb != rows[i].WorkingSetMb ||
                    actual[i].ProcessCount != rows[i].ProcessCount)
                    return false;
            }
        }
        return true;
    }


    private static string PreferenceKey(string key, bool keep) =>
        $"bg:{key}:{(keep ? "keep" : "unused")}";
}
