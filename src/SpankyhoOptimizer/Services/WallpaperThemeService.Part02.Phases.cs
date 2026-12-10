using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WallpaperThemeService
{

    public static void ApplyPhase(SpankyWallpaperTheme theme)
    {
        Directory.CreateDirectory(Root);

        string source = theme switch
        {
            SpankyWallpaperTheme.DarkWave => DarkWaveSource,
            SpankyWallpaperTheme.NeonWave => NeonWaveSource,
            SpankyWallpaperTheme.PurpleValley => PurpleValleySource,
            _ => NeonWaveSource
        };
        string target = theme switch
        {
            SpankyWallpaperTheme.DarkWave => DarkWavePath,
            SpankyWallpaperTheme.NeonWave => NeonWavePath,
            SpankyWallpaperTheme.PurpleValley => PurpleValleyPath,
            _ => NeonWavePath
        };
        // First verify/copy packaged image, then snapshot all Windows values.
        // A missing installation asset must never partially change the theme.
        EnsurePackagedImage(source, target);
        CaptureOriginalWallpaperOnce();

        using var desktop = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop")
            ?? throw new InvalidOperationException("Nelze otevřít nastavení plochy.");
        using var wallpapers = Registry.CurrentUser.CreateSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers")
            ?? throw new InvalidOperationException("Nelze otevřít historii tapet.");

        var changes = new WallpaperChange[]
        {
            new(false, "WallPaper", target, RegistryValueKind.String),
            new(false, "WallpaperStyle", "10", RegistryValueKind.String),
            new(false, "TileWallpaper", "0", RegistryValueKind.String),
            new(false, "JPEGImportQuality", 100, RegistryValueKind.DWord),
            new(true, "BackgroundType", 0, RegistryValueKind.DWord),
            new(true, "BackgroundHistoryPath0", target, RegistryValueKind.String)
        };
        string originalPath = desktop.GetValue(
            "WallPaper", string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames)
            as string ?? string.Empty;

        RegistryKey SelectKey(WallpaperChange change) =>
            change.History ? wallpapers : desktop;

        CommitWallpaperChanges(
            changes,
            change => ReadOriginalWallpaperValue(SelectKey(change), change.Name),
            change => SelectKey(change).SetValue(change.Name, change.Value, change.Kind),
            change => SelectKey(change).DeleteValue(change.Name, throwOnMissingValue: false),
            () =>
            {
                bool applied = RustNativeCore.TrySetDesktopWallpaper(target, out bool nativeOk, out _)
                    ? nativeOk
                    : SystemParametersInfo(
                        SpiSetDeskWallpaper, 0, target, SpifUpdateIniFile | SpifSendWinIniChange);
                if (!applied)
                    throw new InvalidOperationException("Windows pozadí se nepodařilo aplikovat.");
                if (!string.Equals(CurrentWallpaper, target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Windows nepotvrdil nové obrazové pozadí.");
            },
            () =>
            {
                bool restored = RustNativeCore.TrySetDesktopWallpaper(originalPath, out bool nativeOk, out _)
                    ? nativeOk
                    : SystemParametersInfo(
                        SpiSetDeskWallpaper, 0, originalPath, SpifUpdateIniFile | SpifSendWinIniChange);
                if (!restored)
                    throw new InvalidOperationException("Windows nepotvrdil obnovení původní tapety.");
            });
    }
}

