using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void WallpaperSmokeCheck(bool pass, string scenario)
    {
        if (!pass)
            throw new InvalidOperationException("WALLPAPER_QUALITY_SMOKE_FAIL: " + scenario);
    }

    private static void CheckWallpaperDefinitionCases()
    {
        // 1. Preserve public catalogue identity and UI metadata.
        TweakDefinition tweak = WallpaperQualityTweak();
        WallpaperSmokeCheck(tweak.Id == WallpaperQualityId && tweak.Section == "ui" &&
              tweak.Group == "Vzhled Windows" &&
              tweak.Risk == TweakRisk.Optional && !tweak.Recommended &&
              !tweak.RestartRequired && !tweak.RequiresAdmin &&
              tweak.MinWindowsBuild == 22000 && tweak.RegistryHive == RegistryHive.CurrentUser &&
              tweak.RegistryPath == WallpaperQualityKey &&
              tweak.RegistryValueName == "JPEGImportQuality" &&
              tweak.RegistryEnabledValue == 100 &&
              tweak.RevertMode == "OriginalRegistryValue" &&
              tweak.RevertAsync is not null,
              "catalog contract");

        // 2. Use a new dedicated backup to avoid stale generic-factory snapshots.
        WallpaperSmokeCheck(WallpaperQualityBackupId == "gt.ui.wallpaperquality.original-v1" &&
              WallpaperQualityBackupId != WallpaperQualityId,
              "separate original backup version");

        // 3-5. Restore must not remove a missing/external target.
        WallpaperSmokeCheck(CanRestoreWallpaperQuality(true, true), "owned DWORD 100");
        WallpaperSmokeCheck(!CanRestoreWallpaperQuality(true, false), "changed value protected");
        WallpaperSmokeCheck(!CanRestoreWallpaperQuality(false, true) &&
              !CanRestoreWallpaperQuality(false, false), "missing path protected");

    }

    private sealed class WallpaperSmokeState
    {
        internal int? Current { get; set; } = 75;
        internal int? Original { get; set; }
        internal bool BackedUp { get; set; }
        internal int Captures { get; set; }
        internal int Writes { get; set; }
        internal int Restores { get; set; }
        internal bool Failed { get; set; }
        internal int OldWrites { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static WallpaperSmokeState CreateWallpaperSmokeState()
    {
        var state = new WallpaperSmokeState();
        state.Capture = token =>
        {
            WallpaperSmokeCheck(!token.IsCancellationRequested, "capture token");
            state.Captures++;
            if (!state.BackedUp) { state.Original = state.Current; state.BackedUp = true; }
            return Task.CompletedTask;
        };
        state.Apply = token =>
        {
            WallpaperSmokeCheck(!token.IsCancellationRequested, "write token");
            state.Writes++;
            state.Current = 100;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            WallpaperSmokeCheck(!token.IsCancellationRequested, "restore token");
            state.Restores++;
            if (!state.BackedUp)
                throw new InvalidOperationException("original backup missing");
            state.Current = state.Original;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunWallpaperMutationCasesAsync(WallpaperSmokeState state)
    {
        // 6-7. Nondefault 75 -> 100 -> precise original 75.
        await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Current == 100 && state.Original == 75 && state.Captures == 1 &&
              state.Writes == 1 && state.Restores == 0, "enable quality");
        await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Current == 75 && state.Captures == 1 && state.Writes == 1 && state.Restores == 1,
              "restore original 75");

        // 8. The dangerous prior bug: already-maximum state.Original 100 remains
        // 100 on OFF, never gets removed by a fallback delete-on-disable.
        state.Current = 100; state.BackedUp = false; state.Original = null;
        await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Current == 100 && state.Original == 100,
            "originally maximum 100 preserved");

        // 9. Originally absent JPEGImportQuality must be absent again on OFF.
        state.Current = null; state.BackedUp = false; state.Original = null;
        await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Current is null && state.Original is null,
            "originally absent remains absent");

        // 10. Repeat ON cannot change the first backup baseline.
        state.Current = 65; state.BackedUp = false; state.Original = null;
        await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteWallpaperQualityMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Original == 65 && state.Current == 100, "repeat ON preserves original");
        await ExecuteWallpaperQualityMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        WallpaperSmokeCheck(state.Current == 65, "repeat ON reverted original");
    }
}

