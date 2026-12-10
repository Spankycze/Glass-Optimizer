using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunManualBackgroundActionsParityPhase()
    {
        var rows = new List<StartupEntry>();
        int id = 0;
        foreach (Def def in Definitions)
        {
            string name = def.Label;
            string executable = def.Processes[0] + ".exe";
            var row = new StartupEntry(
                (++id).ToString(System.Globalization.CultureInfo.InvariantCulture),
                name, @"C:\Apps\" + executable,
                Microsoft.Win32.RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                true, name, @"C:\Apps\" + executable);
            rows.Add(row);
            rows.Add(row with { Enabled = false });
            rows.Add(row with { CanToggle = false });
            rows.Add(row with { Command = row.Command.ToUpperInvariant() });
        }
        foreach (Def def in Definitions)
        {
            Def original = Definitions.First(x => x.Key.Equals(
                def.Key.ToUpperInvariant(), StringComparison.OrdinalIgnoreCase));
            if (!ReferenceEquals(original, ResolveDefinition(def.Key)) ||
                !ReferenceEquals(original,
                    ResolveDefinition(def.Key.ToUpperInvariant())))
                return false;
            StartupEntry[] expected = rows.Where(x =>
                x.Enabled && x.CanToggle && MatchesStartup(x, original)).ToArray();
            List<StartupEntry> actual = SelectToggleableStartupMatches(
                ResolveDefinition(def.Key), rows);
            if (!actual.SequenceEqual(expected)) return false;
        }
        try { _ = ResolveDefinition("not-an-app"); return false; }
        catch (ArgumentException) { }
        try { _ = ResolveDefinition(null!); return false; }
        catch (ArgumentException) { }

        string[][] profiles =
        {
            Array.Empty<string>(),
            new[] { "bg:spotify:keep", "BG:SPOTIFY:UNUSED", "misc" },
            new[] { "misc", "MISC", "bg:spotify:keep",
                    "bg:discord:unused", "bg:spotify:keep" },
            new[] { "bg:spotify:unused", "theme:dark",
                    "bg:steam:keep", "bg:spotify:keep" }
        };
        foreach (string[] profile in profiles)
        foreach (string key in new[] { "spotify", "SPOTIFY", "discord", "unknown" })
        foreach (BackgroundAppPreference preference in Enum.GetValues<BackgroundAppPreference>())
        {
            string keep = PreferenceKey(key, true);
            string unused = PreferenceKey(key, false);
            var expected = profile.Where(x =>
                !x.Equals(keep, StringComparison.OrdinalIgnoreCase) &&
                !x.Equals(unused, StringComparison.OrdinalIgnoreCase)).ToList();
            if (preference == BackgroundAppPreference.Keep) expected.Add(keep);
            else if (preference == BackgroundAppPreference.Unused) expected.Add(unused);
            if (!ReplacePreferenceKeys(profile, key, preference)
                    .SequenceEqual(expected))
                return false;
            // The fallback cannot consume an arbitrary one-shot enumerable
            // twice. It must agree with the array optimized path.
            static IEnumerable<string> Stream(string[] source)
            {
                foreach (string item in source) yield return item;
            }
            if (!ReplacePreferenceKeys(Stream(profile), key, preference)
                    .SequenceEqual(expected))
                return false;
        }
        return true;
    }
}

