using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ThemeModeSmokeCheck(bool pass, string scenario)
    {
        if (!pass) throw new InvalidOperationException(
            "THEME_MODE_SMOKE_FAIL: " + scenario);
    }

    private static void CheckThemeDefinitionCases()
    {
        // 1-2. Both user-visible entries retain IDs, registry targets and
        // no elevation/restart requirements. Explicit Revert is supported.
        string[] ids = ["gt.ui.darkapps", "gt.ui.darksystem"];
        string[] values = ["AppsUseLightTheme", "SystemUsesLightTheme"];
        var definitions = UiTweaks().Where(t =>
            ids.Contains(t.Id, StringComparer.Ordinal)).ToArray();
        ThemeModeSmokeCheck(definitions.Length == 2 &&
              definitions.Select(t => t.Id).SequenceEqual(ids) &&
              definitions.Select(t => t.RegistryValueName).SequenceEqual(values) &&
              definitions.All(t =>
                  t.Section == "ui" && t.Group == "Vzhled Windows" &&
                  !t.Recommended && !t.RequiresAdmin && !t.RestartRequired &&
                  t.RegistryHive == RegistryHive.CurrentUser &&
                  t.RegistryPath == WindowsThemePath &&
                  t.RegistryEnabledValue == 0 &&
                  t.RevertAsync is not null &&
                  t.RevertMode == "OriginalRegistryValue"),
            "both theme catalogue entries");

    }

    private sealed class ThemeModeSmokeState
    {
        internal int? Current { get; set; } = 1;
        internal int? Original { get; set; }
        internal bool BackedUp { get; set; }
        internal int Captured { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool FailedCapture { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Write { get; set; } = null!;
        internal Func<CancellationToken, Task<bool>> Restore { get; set; } = null!;
    }

    private static ThemeModeSmokeState CreateThemeModeSmokeState()
    {
        var state = new ThemeModeSmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            if (!state.BackedUp) { state.Original = state.Current; state.BackedUp = true; }
            return Task.CompletedTask;
        };
        state.Write = _ =>
        {
            state.Writes++;
            state.Current = 0;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            ThemeModeSmokeCheck(!ct.IsCancellationRequested, "rollback token");
            state.Restores++;
            if (!state.BackedUp) return Task.FromResult(false);
            state.Current = state.Original;
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunThemeMutationCasesAsync(ThemeModeSmokeState state)
    {
        await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Current == 0 && state.Original == 1 && state.Captured == 1 && state.Writes == 1 &&
              state.Restores == 0, "light to dark");
        await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Current == 1 && state.Captured == 1 && state.Writes == 1 && state.Restores == 1,
              "restore original light");

        // 5-6. Original DARK is preserved on OFF, never forced Light (1).
        state.Current = 0; state.BackedUp = false; state.Original = null;
        await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Current == 0 && state.Original == 0, "restore preexisting dark");

        // 7. Original missing registry value is preserved as missing.
        state.Current = null; state.BackedUp = false; state.Original = null;
        await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Current is null && state.Original is null, "restore initial missing DWORD");

        // 8. Repeated ON must never replace first state.Original backup.
        state.Current = 1; state.BackedUp = false; state.Original = null;
        await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        await ExecuteThemeModeMutationAsync(true, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Original == 1 && state.Current == 0, "repeated ON first original");
        await ExecuteThemeModeMutationAsync(false, state.Capture, state.Write, state.Restore, CancellationToken.None);
        ThemeModeSmokeCheck(state.Current == 1, "repeat ON original restoration");
    }
}

