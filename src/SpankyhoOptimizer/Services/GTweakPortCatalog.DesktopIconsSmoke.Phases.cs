using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void DesktopIconsSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "DESKTOP_ICONS_SMOKE_FAIL: " + scenario);
    }

    private static void CheckDesktopIconsDefinitionCases()
    {
        // 1: All six existing icon tweaks retain their catalogue identifiers,
        // DWORD target metadata and independent original-value restore.
        string[] ids =
        [
            "gt.ui.iconpc", "gt.ui.iconnetwork", "gt.ui.iconrecycle",
            "gt.ui.iconcontrol", "gt.ui.iconuser", "gt.ui.icononedrive"
        ];
        var icons = UiTweaks().Where(x => ids.Contains(x.Id, StringComparer.Ordinal)).ToArray();
        DesktopIconsSmokeCheck(icons.Length == 6 &&
               icons.Select(x => x.Id).SequenceEqual(ids) &&
               icons.All(x => x.Section == "ui" && x.Group == "Plocha / ikony" &&
                   !x.Recommended && !x.RequiresAdmin && !x.RestartRequired &&
                   x.RevertMode == "OriginalRegistryValue" && x.RevertAsync is not null &&
                   x.RegistryHive == Microsoft.Win32.RegistryHive.CurrentUser &&
                   x.RegistryPath == DesktopIconRegistryPath &&
                   x.RegistryEnabledValue == 0 && !string.IsNullOrWhiteSpace(x.RegistryValueName)),
               "six stable catalogue entries");
    }

    private sealed class DesktopIconsSmokeState
    {
        internal int Saves { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal int WritesBefore { get; set; }
        internal Func<CancellationToken, Task> Save { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static DesktopIconsSmokeState CreateDesktopIconsSmokeState()
    {
        var state = new DesktopIconsSmokeState();
        state.Save = _ =>
        {
            state.Saves++;
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            DesktopIconsSmokeCheck(!ct.IsCancellationRequested, "recovery received cancelled token");
            state.Restores++;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunDesktopIconsMutationCasesAsync(DesktopIconsSmokeState state)
    {
        // 2: ON state.Saves before changing one icon.
        await ExecuteDesktopIconMutationAsync(true, state.Save, state.Write, state.Restore, CancellationToken.None);
        DesktopIconsSmokeCheck(state.Saves == 1 && state.Writes == 1 && state.Restores == 0, "show icon");

        // 3: OFF state.Restores original; it never substitutes DWORD=1.
        await ExecuteDesktopIconMutationAsync(false, state.Save, state.Write, state.Restore, CancellationToken.None);
        DesktopIconsSmokeCheck(state.Saves == 1 && state.Writes == 1 && state.Restores == 1, "original on OFF");

        // 4: A failed registry state.Write recovers the original.
        bool failedWrite = false;
        try
        {
            await ExecuteDesktopIconMutationAsync(true, state.Save,
                _ => throw new IOException("injected DWORD write fault"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedWrite = true; }
        DesktopIconsSmokeCheck(failedWrite && state.Restores == 2, "write failure rollback");

        // 5: Wrong DWORD kind or value after state.Write also recovers.
        bool badReadback = false;
        try
        {
            await ExecuteDesktopIconMutationAsync(true, state.Save,
                _ => throw new InvalidDataException("injected readback mismatch"),
                state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { badReadback = true; }
        DesktopIconsSmokeCheck(badReadback && state.Restores == 3, "readback rollback");
    }

    private static async Task RunDesktopIconsFaultCasesAsync(DesktopIconsSmokeState state)
    {
        await RunDesktopIconsFaultCases69Async(state);
        await RunDesktopIconsFaultCases1013Async(state);
    }
}

