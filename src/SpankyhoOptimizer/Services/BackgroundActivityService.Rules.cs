using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{
    // AI only requires process presence and the user's Keep/Unused intent.
    // Startup matching and working-set sorting belong to the normal UI;
    // computing them during every AI pass produces unused allocations.
    internal static bool NeedsStartupScoring(bool includeDormant) =>
        RustNativeCore.TryBgNeedsStartupScoring(includeDormant, out bool needsScoring)
            ? needsScoring
            : !includeDormant;

    // Use the same exact user preference snapshot for presence decisions
    // and the subsequent AI safety gate; no second disk/cache hydration.
    internal static UserFeatureProfile ResolveProfile(
        UserFeatureProfile? supplied) =>
        supplied ?? UserFeatureProfileService.Load();

    // Pure synthetic snapshot proof: indexed reads are case-insensitive,
    // are exact to the captured app identity, and reject partial/reordered
    // inventories instead of treating someone else's process as absent.
    internal static bool RunAiObservedIndexSmoke()
    {
        var states = new BackgroundActivityState[AiDefinitions.Length + 1];
        for (int i = 0; i < AiDefinitions.Length; i++)
        {
            Def definition = AiDefinitions[i];
            states[i] = new BackgroundActivityState(
                definition.Key, definition.Label, definition.Processes,
                i + 1, 0, 0, BackgroundAppPreference.Unknown, 0, 0);
        }
        var snapshot = new AiObservedSnapshot(states);
        foreach (Def definition in AiDefinitions)
        {
            if (!snapshot.TryGetValue(definition.Key.ToUpperInvariant(),
                    out BackgroundActivityState found) ||
                !found.Key.Equals(definition.Key, StringComparison.Ordinal))
                return false;
        }
        if (snapshot.TryGetValue("FIREFOX", out _) ||
            snapshot.TryGetValue("windows-security", out _) ||
            snapshot.TryGetValue("onedrive", out _) ||
            new AiObservedSnapshot(Array.Empty<BackgroundActivityState>())
                .TryGetValue("steam", out _))
            return false;

        // Even if an inventory is unexpectedly reordered, fail closed
        // instead of returning the process count of another application.
        // Steam is intentionally no longer an AI-owned candidate. Use an
        // actual current AI slot for the reordered-identity proof instead of
        // indexing a removed legacy entry.
        string probeKey = AiDefinitions[0].Key;
        int probeIndex = AiStateIndices[probeKey];
        var changed = (BackgroundActivityState[])states.Clone();
        changed[probeIndex] = new BackgroundActivityState(
            "discord", "Wrong identity", Array.Empty<string>(), 99, 0, 0,
            BackgroundAppPreference.Unknown, 0, 0);
        return !new AiObservedSnapshot(changed).TryGetValue(probeKey, out _);
    }

    // In-memory oracle verifies the original stable LINQ UI ordering.
    // The UI can discard dormant Unknown rows before allocating their
    // BackgroundActivityState objects. Compare that pre-filtered prefix
    // against the PREVIOUS projection (which allocated every row first),
    // including stable equal-memory/equal-label ordering and zero rows.
    internal static bool RunUiPreAllocationFilterParitySmoke()
    {
        for (int count = 0; count <= Definitions.Length; count++)
        for (int variant = 0; variant < 9; variant++)
        {
            var previousRows = new BackgroundActivityState[count];
            for (int i = 0; i < count; i++)
            {
                bool running = (i + variant) % 4 == 0;
                int startup = (i + variant) % 5 == 0 ? 2 : 0;
                BackgroundAppPreference preference = variant switch
                {
                    0 => BackgroundAppPreference.Unknown,
                    1 => BackgroundAppPreference.Keep,
                    2 => BackgroundAppPreference.Unused,
                    _ => i % 3 == 0 ? BackgroundAppPreference.Keep :
                        BackgroundAppPreference.Unknown
                };
                previousRows[i] = new BackgroundActivityState(
                    "sample-" + i,
                    i % 2 == 0 ? "Écho" : "écho",
                    Array.Empty<string>(), running ? 2 : 0,
                    (i + variant) % 3 == 0 ? 12.25 : 0d, 0,
                    preference, startup, startup);
            }
            BackgroundActivityState[] expected = previousRows
                .Where(x => x.ProcessCount > 0 ||
                    x.TotalStartupMatches > 0 ||
                    x.Preference != BackgroundAppPreference.Unknown)
                .OrderByDescending(x => x.WorkingSetMb)
                .ThenBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            var working = new BackgroundActivityState[count];
            int used = 0;
            foreach (BackgroundActivityState row in previousRows)
                if (row.ProcessCount != 0 || row.TotalStartupMatches != 0 ||
                    row.Preference != BackgroundAppPreference.Unknown)
                    working[used++] = row;
            BackgroundActivityState[] actual =
                ProjectUiStatesStable(working, used);
            if (!actual.SequenceEqual(expected) ||
                (used == count && !ReferenceEquals(actual, working)) ||
                used != expected.Length)
                return false;
            // The sorter must reuse exact original immutable row identities.
            foreach (BackgroundActivityState state in actual)
                if (!previousRows.Any(x => ReferenceEquals(x, state)))
                    return false;
        }
        return true;
    }

    internal static bool RunUiProjectionParitySmoke()
    {
        for (int length = 0; length <= Definitions.Length; length++)
        for (int variant = 0; variant < 7; variant++)
        {
            var source = new BackgroundActivityState[length];
            for (int i = 0; i < length; i++)
            {
                source[i] = new BackgroundActivityState(
                    "fixture" + i, i % 2 == 0 ? "Stejný" : "stejný",
                    Array.Empty<string>(), (i + variant) % 3 == 0 ? 1 : 0,
                    (i + variant) % 5 == 0 ? 12.5 : 0,
                    0, variant % 3 == 0 ? BackgroundAppPreference.Keep :
                        BackgroundAppPreference.Unknown,
                    0, (i + variant) % 4 == 0 ? 1 : 0);
            }
            var expected = source.Where(x => x.ProcessCount > 0 ||
                    x.TotalStartupMatches > 0 ||
                    x.Preference != BackgroundAppPreference.Unknown)
                .OrderByDescending(x => x.WorkingSetMb)
                .ThenBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
            var working = (BackgroundActivityState[])source.Clone();
            var actual = ProjectUiStatesStable(working);
            if (!actual.SequenceEqual(expected) ||
                (expected.Length == source.Length &&
                 !ReferenceEquals(actual, working)))
                return false;
        }
        return true;
    }

    // Pure semantic oracle for a bounded four-field UTF-16 span formatter.
    // The fallback must preserve arbitrarily long startup commands, and a
    // match can span the *spaces inserted between fields* (not just fields
    // independently). No real startup inventory or Windows state is read.
    internal static bool RunStartupSearchSpanParitySmoke()
    {
        var cases = new (string? Name, string? Command,
            string? FilePath, string? Publisher)[]
        {
            (null, null, null, null),
            ("", "", "", ""),
            ("steam", "exe", "", ""),
            ("STEAM", "EXE", @"C:\steam.exe", "Valve"),
            ("a b", " c", "D E", " F "),
            ("é É e", "Türk İ i", "Σ σ ς", "😀 Rocket"),
            ("Dropbox", "Windows updater", @"C:\Spaces\app launcher.exe",
                "A S U S"),
            (new string('x', BackgroundStartupSearchPolicy.ScratchCharacters - 3),
                "", "", ""),
            (new string('x', BackgroundStartupSearchPolicy.ScratchCharacters - 2),
                "", "", ""),
            ("short", new string('q', 8192), "last", "vendor")
        };
        string[] tokens = { "", " ", "  ", "m e", "E C", "x", "xx",
            "steam", "EXE", "valve", "no-match", "app launcher",
            "Türk", "İ", "i", "é", "Σ", "σ", "ς", "😀",
            "Windows updater", "q", "last vendor", "  F " };
        Span<char> scratch = stackalloc char[
            BackgroundStartupSearchPolicy.ScratchCharacters];
        foreach (var sample in cases)
        {
            string legacy = BackgroundStartupSearchPolicy.BuildSearchText(
                sample.Name, sample.Command, sample.FilePath, sample.Publisher);
            ReadOnlySpan<char> formatted = BackgroundStartupSearchPolicy.FormatInto(
                sample.Name, sample.Command, sample.FilePath, sample.Publisher,
                scratch);
            if (legacy.Length <= scratch.Length)
            {
                if (!formatted.SequenceEqual(legacy.AsSpan())) return false;
            }
            else if (!formatted.IsEmpty) return false;
            foreach (string token in tokens)
            {
                bool legacyMatch = legacy.Contains(token,
                    StringComparison.OrdinalIgnoreCase);
                bool current = BackgroundStartupSearchPolicy.MatchesFields(
                    sample.Name, sample.Command, sample.FilePath,
                    sample.Publisher, new[] { token });
                if (legacyMatch != current) return false;
            }
            foreach (string[] combined in new[]
            {
                new[] { "not-found", "m e" },
                new[] { "not-found", "no-match" },
                new[] { "not-found", " ", "steam" },
                Array.Empty<string>()
            })
            {
                bool legacyMatch = combined.Any(t => legacy.Contains(t,
                    StringComparison.OrdinalIgnoreCase));
                bool current = BackgroundStartupSearchPolicy.MatchesFields(
                    sample.Name, sample.Command, sample.FilePath,
                    sample.Publisher, combined);
                if (legacyMatch != current) return false;
            }
        }
        return true;
    }


}
