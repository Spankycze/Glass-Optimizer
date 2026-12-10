using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunUiStartupSinglePassParitySmokePhase2(Span<int> totals, Span<int> enabled)
    {
        foreach (int size in new[] { 0, 1, 2, 5, 17, 64, 127 })
        foreach (int variant in new[] { 0, 1, 2, 3 })
        {
            var rows = new List<StartupEntry>(size);
            for (int i = 0; i < size; i++)
            {
                string name = ((i + variant) % 9) switch
                {
                    0 => "steam client", 1 => "Discord", 2 => "phone",
                    3 => "Spotify", 4 => "Xbox app", 5 => "widgetservice",
                    6 => "copilot", 7 => "Battle.net", _ => "not managed"
                };
                string command = ((i + variant) % 7) switch
                {
                    0 => "link", 1 => "riotclient", 2 => "none",
                    3 => "zoom workplace", 4 => "slack.exe",
                    5 => "upc.exe", _ => "EpicGamesLauncher.exe"
                };
                if (variant == 3 && i % 31 == 0)
                    command += new string('x',
                        BackgroundStartupSearchPolicy.ScratchCharacters);
                rows.Add(new StartupEntry(
                    "fixture" + i, name, command,
                    Microsoft.Win32.RegistryHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\Run",
                    (i + variant) % 3 != 0,
                    i % 4 == 0 ? "EA app" : "unknown",
                    i % 3 == 0 ? @"C:\Apps\GalaxyClient.exe" : null));
            }
            var sourceStrings = rows.Select(x =>
                BackgroundStartupSearchPolicy.BuildSearchText(
                    x.Name, x.Command, x.FilePath, x.Publisher)).ToArray();
            // Deliberately dirty stack spans before EVERY sample. The
            // production counting helper must reset them itself, even
            // when no startup items are present.
            totals.Fill(12345);
            enabled.Fill(54321);
            CountStartupMatches(rows, Definitions, totals, enabled,
                CancellationToken.None);
            for (int defIndex = 0; defIndex < Definitions.Length; defIndex++)
            {
                int total = 0, on = 0;
                Def def = Definitions[defIndex];
                for (int i = 0; i < sourceStrings.Length; i++)
                {
                    if (!BackgroundStartupSearchPolicy.MatchesText(
                        sourceStrings[i], def.MatchTokens))
                        continue;
                    total++;
                    if (rows[i].Enabled) on++;
                }
                if (total != totals[defIndex] || on != enabled[defIndex])
                    return false;
            }
        }
        // An already cancelled UI refresh must not consume startup rows.
        return RunUiStartupSinglePassParitySmokePhase();
    }
}
