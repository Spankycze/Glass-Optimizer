using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{
    // Compare the new single startup pass to the original UI algorithm:
    // first retain joined four-field text for EVERY row, then traverse all
    // rows once per definition. Includes empty lists, non-matching rows,
    // repeated labels, disabled rows, null fields and split-word tokens
    // that happen to match ACROSS a joined field separator.
    internal static bool RunUiStartupSinglePassParitySmoke()
    {
        Span<int> totals = stackalloc int[Definitions.Length];
        Span<int> enabled = stackalloc int[Definitions.Length];
        return RunUiStartupSinglePassParitySmokePhase2(totals, enabled);
    }

    // No real startup inventory or user state is touched. Reject any
    // externally changed selection before writing its FIRST row, including
    // changes to commands/tasks/folders and duplicate locator collisions.
    internal static bool RunFreshStartupBatchAdmissionSmoke()
    {
        foreach (Def def in Definitions)
        {
            var expected = new StartupEntry(
                "fixture|" + def.Key, def.MatchTokens[0],
                @"C:\Apps\sample.exe", Microsoft.Win32.RegistryHive.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                true, "Publisher", @"C:\Apps\sample.exe");
            var other = expected with
            {
                Id = "other", Name = "unrelated",
                Command = @"C:\Apps\different.exe",
                FilePath = @"C:\Apps\different.exe"
            };
            if (!MatchesStartup(expected, def) ||
                !HasExactFreshStartupBatch(def,
                    new[] { expected }, new[] { other, expected }) ||
                !HasExactFreshStartupBatch(def,
                    new[] { expected }, new[] {
                        expected with { Id = expected.Id.ToUpperInvariant(),
                            Name = expected.Name.ToUpperInvariant() } }))
                return false;

            var altered = new[]
            {
                expected with { Id = "replacement" },
                expected with { Name = "replacement" },
                expected with { Command = @"C:\Apps\changed.exe" },
                expected with { FilePath = @"C:\Apps\changed.exe" },
                expected with { Hive = Microsoft.Win32.RegistryHive.LocalMachine },
                expected with { View = Microsoft.Win32.RegistryView.Registry32 },
                expected with { RunPath = expected.RunPath + "Once" },
                expected with { SourceKind = "ScheduledTask" },
                expected with { SourceId = "other-task" },
                expected with { Enabled = false },
                expected with { CanToggle = false }
            };
            foreach (StartupEntry invalid in altered)
                if (HasExactFreshStartupBatch(def,
                    new[] { expected }, new[] { invalid }))
                    return false;

            if (HasExactFreshStartupBatch(def,
                    new[] { expected }, Array.Empty<StartupEntry>()) ||
                HasExactFreshStartupBatch(def,
                    new[] { expected }, new[] { expected, expected }) ||
                HasExactFreshStartupBatch(def,
                    new[] { expected, expected }, new[] { expected }))
                return false;

            // Publisher may be obtained from a refreshed metadata source.
            // It must not alter a verified executable/registry identity.
            if (!HasExactFreshStartupBatch(def,
                    new[] { expected },
                    new[] { expected with { Publisher = "New Publisher" } }))
                return false;
        }

        // Tasks and startup-folder sources use the same exact locator and
        // command checks. The UI must not disable a replaced task definition
        // after it displays the old command/name.
        return RunFreshStartupBatchAdmissionSmokePhase();
    }

    // Pure oracle for manual UI actions. No process kill, startup writes,
    // registry reads or user preference saves can happen in this smoke.
    internal static bool RunManualBackgroundActionsParitySmoke()
    {
        return RunManualBackgroundActionsParityPhase();
    }
}