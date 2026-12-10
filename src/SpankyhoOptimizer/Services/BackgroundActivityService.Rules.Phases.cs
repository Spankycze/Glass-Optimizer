using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunUiPreAllocationFilterParitySmokePhase()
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
}

