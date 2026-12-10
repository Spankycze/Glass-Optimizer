using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static class LauncherGamingModeService

{


    private static readonly Dictionary<string, string[]> Processes = new(StringComparer.OrdinalIgnoreCase)

    {

        ["Steam"] = new[] { "steamwebhelper" },

        ["Battle.net"] = new[] { "Battle.net", "Agent" },

        ["Epic Games"] = new[] { "EpicWebHelper" },

        ["EA app"] = new[] { "EADesktop", "EABackgroundService" },

        ["Ubisoft Connect"] = new[] { "upc", "UbisoftConnect", "UplayWebCore" },

        ["Riot Client"] = new[] { "RiotClientServices", "RiotClientUxRender" },

        ["GOG Galaxy"] = new[] { "GalaxyClient Helper", "GalaxyClientService" },

        ["Discord"] = new[] { "Discord" }

    };


    public static Task<string> ApplyAsync(IEnumerable<string> selected) => Task.Run(() =>

    {

        var changed = new List<string>();

        var wanted = LauncherProcessMatcher.BuildIndex(selected, Processes);

        if (wanted.Count > 0)

        {

            // A single native snapshot replaces repeated full-table searches

            // for every selected launcher. Dispose *all* Process wrappers even

            // when an individual process cannot be inspected or modified.

            ProcessSnapshotCleanup.Inspect(Process.GetProcesses, processes =>

            {

                foreach (Process process in processes)

                {

                    try

                    {

                        string name = process.ProcessName;

                        if (!wanted.TryGetValue(name, out List<string>? launchers)) continue;

                        process.PriorityClass = ProcessPriorityClass.BelowNormal;

                        foreach (string launcher in launchers)

                            changed.Add($"{launcher}: {name}");

                    }

                    catch { /* Protected or already exited process. */ }

                }

                return true;

            });

        }

        LogService.Info("Launcher gaming mode: " + string.Join(", ", changed));

        return changed.Count == 0 ? "Neběží žádný vybraný pomocný proces." : "Priorita BelowNormal nastavena:\n" + string.Join("\n", changed.Distinct());

    });


    public static async Task<string> SetStartupAsync(IEnumerable<string> selected, bool enabled)

    {

        var wanted = selected.ToArray();

        var entries = await StartupManagerService.GetAsync();

        var changed = new List<string>();

        foreach (var entry in entries)

        {

            if (entry.Enabled == enabled) continue;

            var launcher = wanted.FirstOrDefault(x =>

                Processes.TryGetValue(x, out var names) &&

                LauncherProcessMatcher.StartupMatches(x, names, entry.Name, entry.Command));

            if (launcher == null) continue;

            await StartupManagerService.SetEnabledAsync(entry, enabled); changed.Add(entry.Name);

        }

        return changed.Count == 0 ? "Nebyla nalezena odpovídající položka po spuštění." : $"{(enabled ? "Obnoveno" : "Vypnuto")}:\n" + string.Join("\n", changed.Distinct());

    }
}
