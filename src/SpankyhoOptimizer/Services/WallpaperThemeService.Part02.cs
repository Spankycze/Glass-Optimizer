using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WallpaperThemeService
{
    internal static string RunWallpaperRollbackSmoke()
    {
        return RunWallpaperRollbackSmokePhase();
    }

    public static void Apply(SpankyWallpaperTheme theme)
    {
        ApplyPhase(theme);
    }

    public static bool RestoreOriginal()
    {
        string? original;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\SpankyhoOptimizer\Themes");
            original = key?.GetValue("OriginalWallpaper") as string;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            LogService.Error("themes", "Original wallpaper lookup failed", ex);
            return false;
        }

        if (string.IsNullOrWhiteSpace(original) || !File.Exists(original))
            return false;

        if (RustNativeCore.TrySetDesktopWallpaper(original, out bool restoredOk, out _))
            return restoredOk;
        return SystemParametersInfo(SpiSetDeskWallpaper, 0, original, SpifUpdateIniFile | SpifSendWinIniChange);
    }

    private static void EnsurePackagedImage(string source, string target)
    {
        if (!File.Exists(source))
            throw new FileNotFoundException("Obrazová tapeta chybí v instalaci Optimizeru.", source);

        bool copy = !File.Exists(target);
        if (!copy)
        {
            try
            {
                var src = new FileInfo(source);
                var dst = new FileInfo(target);
                copy = src.Length != dst.Length || src.LastWriteTimeUtc > dst.LastWriteTimeUtc;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                LogService.Error("themes", "Packaged wallpaper file comparison failed; retrying copy", ex);
                copy = true;
            }
        }

        if (copy)
            File.Copy(source, target, true);
    }

    private static void CaptureOriginalWallpaperOnce()
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\SpankyhoOptimizer\Themes");
        if (key?.GetValue("OriginalWallpaper") is string existing && !string.IsNullOrWhiteSpace(existing))
            return;

        string current = CurrentWallpaper;
        if (!string.IsNullOrWhiteSpace(current) &&
            !current.Contains(Path.Combine("Spankyho Optimizer", "Wallpapers"), StringComparison.OrdinalIgnoreCase))
            key?.SetValue("OriginalWallpaper", current, RegistryValueKind.String);
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);
}
