using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShortcutAppearanceService
{
    private const string ShellIconsPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    private const string UserShellIconsPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons";
    private const string ExplorerPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string BackupPath = @"Software\SpankyhoOptimizer\ShortcutAppearance";
    private const int OverlayIconFormatVersion = 3;

    private static string NoArrowIconPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "Assets", "blank-shortcut.ico");

    private static string NoArrowIconRegistryValue => NoArrowIconPath + ",0";

    public static bool ShortcutArrowHidden()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ShellIconsPath);
        string value = Convert.ToString(key?.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)) ?? string.Empty;
        return (string.Equals(value, NoArrowIconPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, NoArrowIconRegistryValue, StringComparison.OrdinalIgnoreCase)) &&
               IsTransparentIconCurrent();
    }

    public static bool ShortcutSuffixDisabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ExplorerPath);
        return key?.GetValue("link") is byte[] bytes && bytes.Length >= 4 && bytes.Take(4).All(b => b == 0);
    }

    public static async Task SetShortcutArrowHiddenAsync(bool hidden, CancellationToken token = default)
    {
        CleanupLegacyOverride();
        using var backup = Registry.CurrentUser.CreateSubKey(BackupPath, true);
        using var machine = Registry.LocalMachine.CreateSubKey(ShellIconsPath, true);

        if (hidden)
        {
            EnsureTransparentIcon();
            backup.SetValue("OverlayIconFormatVersion", OverlayIconFormatVersion, RegistryValueKind.DWord);
            if (backup.GetValue("Saved") is null)
            {
                object? current = machine.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                string currentText = Convert.ToString(current) ?? string.Empty;
                bool legacySpanky = currentText.Contains("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase) ||
                                    currentText.Contains("blank.ico", StringComparison.OrdinalIgnoreCase) ||
                                    currentText.Contains("shell32.dll,-50", StringComparison.OrdinalIgnoreCase);
                backup.SetValue("Saved", 1, RegistryValueKind.DWord);
                backup.SetValue("Had29", current is not null && !legacySpanky ? 1 : 0, RegistryValueKind.DWord);
                if (current is not null && !legacySpanky)
                    backup.SetValue("Original29", currentText, RegistryValueKind.String);
            }
            machine.SetValue("29", NoArrowIconRegistryValue, RegistryValueKind.String);
        }
        else
        {
            bool had29 = Convert.ToInt32(backup.GetValue("Had29", 0)) == 1;
            if (had29)
                machine.SetValue("29", Convert.ToString(backup.GetValue("Original29")) ?? string.Empty, RegistryValueKind.String);
            else
                machine.DeleteValue("29", false);
        }

        // Explicit user action: do the expensive but reliable refresh.
        await GTweakMaintenanceService.ClearIconCacheAsync(token);
        await RefreshShellAsync(token);
        backup.SetValue("NeedsCacheRefresh", 0, RegistryValueKind.DWord);
    }

    public static async Task<bool> MigrateLegacyShortcutOverlayAsync(CancellationToken token = default)
    {
        using var machine = Registry.LocalMachine.OpenSubKey(ShellIconsPath, writable: true);
        if (machine == null)
        {
            EnsureTransparentIcon();
            return false;
        }
        using var backup = Registry.CurrentUser.CreateSubKey(BackupPath, true);
        return await MigrateLegacyShortcutOverlayCoreAsync(machine, backup, NoArrowIconPath, applyShellChanges: true, token);
    }

    // Path/registry-key core shared by the production startup migration and the
    // isolated persistence smoke. The smoke must never write the real HKLM shell
    // icon value, the real HKCU backup, the user's legacy override or the
    // ProgramData icon, and must never invoke a real shell/icon-cache refresh.
    private static async Task<bool> MigrateLegacyShortcutOverlayCoreAsync(
        RegistryKey machine,
        RegistryKey backup,
        string iconPath,
        bool applyShellChanges,
        CancellationToken token)
    {
        string iconRegistryValue = iconPath + ",0";
        bool iconRepaired = EnsureTransparentIconAt(iconPath);
        string current = Convert.ToString(machine.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)) ?? string.Empty;
        bool targetCurrent = string.Equals(current, iconRegistryValue, StringComparison.OrdinalIgnoreCase);
        bool legacy = current.Contains("shell32.dll,-50", StringComparison.OrdinalIgnoreCase) ||
                      current.Contains("shell32.dll,50", StringComparison.OrdinalIgnoreCase) ||
                      current.Contains("SpankyhoOptimizer\\blank-shortcut.ico", StringComparison.OrdinalIgnoreCase) ||
                      string.Equals(current, iconPath, StringComparison.OrdinalIgnoreCase);

        // Current registry target is already correct. Upgrade/repair the icon file silently,
        // but never restart Explorer during application startup. Explicit tweak Apply performs
        // the full cache rebuild; startup only invalidates the shell view.
        if (targetCurrent)
        {
            int formatVersion = Convert.ToInt32(backup.GetValue("OverlayIconFormatVersion", 0));
            if (iconRepaired || formatVersion != OverlayIconFormatVersion)
            {
                backup.SetValue("OverlayIconFormatVersion", OverlayIconFormatVersion, RegistryValueKind.DWord);
                backup.SetValue("NeedsCacheRefresh", 1, RegistryValueKind.DWord);
                if (applyShellChanges) await RefreshShellAsync(token);
                LogService.Info("explorer", "Transparent shortcut overlay upgraded to multi-size format; full cache rebuild queued for explicit shortcut Apply.");
                return true;
            }
            return false;
        }

        if (!legacy) return false;

        backup.SetValue("Saved", 1, RegistryValueKind.DWord);
        backup.SetValue("Had29", 0, RegistryValueKind.DWord);
        backup.SetValue("OverlayIconFormatVersion", OverlayIconFormatVersion, RegistryValueKind.DWord);
        machine.SetValue("29", iconRegistryValue, RegistryValueKind.String);
        backup.SetValue("NeedsCacheRefresh", 1, RegistryValueKind.DWord);
        if (applyShellChanges)
        {
            CleanupLegacyOverride();
            await RefreshShellAsync(token);
        }
        LogService.Info("explorer", "Legacy shortcut overlay migrated without restarting Explorer; full cache rebuild deferred until explicit shortcut tweak apply.");
        return true;
    }


}
