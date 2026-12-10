using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WallpaperThemeService
{

    internal static string RunWallpaperRollbackSmokePhase()
    {
        WallpaperChange[] changes =
        {
            new(false, "WallPaper", "new.jpg", RegistryValueKind.String),
            new(false, "WallpaperStyle", "10", RegistryValueKind.String),
            new(false, "TileWallpaper", "0", RegistryValueKind.String),
            new(false, "JPEGImportQuality", 100, RegistryValueKind.DWord),
            new(true, "BackgroundType", 0, RegistryValueKind.DWord),
            new(true, "BackgroundHistoryPath0", "new.jpg", RegistryValueKind.String)
        };

        static string Key(WallpaperChange change) =>
            (change.History ? "H:" : "D:") + change.Name;

        void Case(bool failDuringWrite)
        {
            var initial = new Dictionary<string, WallpaperSaved>(StringComparer.OrdinalIgnoreCase)
            {
                ["D:WallPaper"] = new(true, "old.jpg", RegistryValueKind.ExpandString),
                ["D:WallpaperStyle"] = new(true, "6", RegistryValueKind.String),
                ["D:JPEGImportQuality"] = new(true, 85, RegistryValueKind.DWord),
                ["H:BackgroundType"] = new(true, 1, RegistryValueKind.DWord),
                ["H:BackgroundHistoryPath0"] = new(true, "history.jpg", RegistryValueKind.String)
            };
            var values = new Dictionary<string, WallpaperSaved>(initial, StringComparer.OrdinalIgnoreCase);
            int recoveryCount = 0;
            bool injected = false;
            bool rejected = false;
            try
            {
                CommitWallpaperChanges(
                    changes,
                    change => values.TryGetValue(Key(change), out var existing)
                        ? existing : new WallpaperSaved(false, null, RegistryValueKind.String),
                    change =>
                    {
                        values[Key(change)] = new WallpaperSaved(true, change.Value, change.Kind);
                        if (failDuringWrite && change.History &&
                            change.Name == "BackgroundHistoryPath0" && !injected)
                        {
                            injected = true;
                            throw new IOException("synthetic write succeeded then reported failure");
                        }
                    },
                    change => { values.Remove(Key(change)); },
                    () =>
                    {
                        if (!failDuringWrite)
                            throw new InvalidOperationException("synthetic Windows wallpaper confirmation failure");
                    },
                    () => recoveryCount++);
            }
            catch (IOException) when (failDuringWrite) { rejected = true; }
            catch (InvalidOperationException) when (!failDuringWrite) { rejected = true; }

            if (!rejected || recoveryCount != 1 || values.Count != initial.Count ||
                initial.Any(item =>
                    !values.TryGetValue(item.Key, out var restored) ||
                    !Equals(restored.Value, item.Value.Value) ||
                    restored.Kind != item.Value.Kind))
                throw new InvalidOperationException(
                    "Failed wallpaper apply lost original path/style/history or registry value types.");
        }

        Case(failDuringWrite: true);
        Case(failDuringWrite: false);
        return "WALLPAPER_TRANSACTION_SMOKE_OK postWriteRollback=true " +
            "systemRejectRollback=true metadataKindsPreserved=true registryWrites=0";
    }
}

