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

    internal static async Task<string> RunIsolatedPersistenceSmokeAsyncPhase(string root, string machinePath, string backupPath, string tempDir, string iconPath, string iconRegistryValue)
    {
        try
        {
            Directory.CreateDirectory(tempDir);
            using (var machine = Registry.CurrentUser.CreateSubKey(machinePath, true))
            using (var backup = Registry.CurrentUser.CreateSubKey(backupPath, true))
            {
                if (!EnsureTransparentIconAt(iconPath))
                    throw new InvalidOperationException("Shortcut overlay isolated icon was not created.");
                byte[] firstIcon = await File.ReadAllBytesAsync(iconPath).ConfigureAwait(false);
                if (EnsureTransparentIconAt(iconPath))
                    throw new InvalidOperationException("Shortcut overlay isolated icon was rewritten although already current.");
                byte[] secondIcon = await File.ReadAllBytesAsync(iconPath).ConfigureAwait(false);
                if (!firstIcon.SequenceEqual(secondIcon))
                    throw new InvalidOperationException("Shortcut overlay isolated icon read-back differs.");

                // A user value that is neither ours nor a known legacy form must stay untouched.
                machine.SetValue("29", "shell32.dll,42", RegistryValueKind.String);
                if (await MigrateLegacyShortcutOverlayCoreAsync(machine, backup, iconPath, applyShellChanges: false, CancellationToken.None))
                    throw new InvalidOperationException("Shortcut overlay isolated smoke claimed a foreign shell icon value.");
                if (!string.Equals(Convert.ToString(machine.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)),
                        "shell32.dll,42", StringComparison.Ordinal))
                    throw new InvalidOperationException("Shortcut overlay isolated smoke changed a foreign shell icon value.");
                if (backup.ValueCount != 0)
                    throw new InvalidOperationException("Shortcut overlay isolated smoke wrote backup values before migration.");

                machine.SetValue("29", "shell32.dll,-50", RegistryValueKind.String);
                if (!await MigrateLegacyShortcutOverlayCoreAsync(machine, backup, iconPath, applyShellChanges: false, CancellationToken.None))
                    throw new InvalidOperationException("Shortcut overlay isolated legacy migration did not report a change.");
                if (!string.Equals(Convert.ToString(machine.GetValue("29", null, RegistryValueOptions.DoNotExpandEnvironmentNames)),
                        iconRegistryValue, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Shortcut overlay isolated legacy shell icon read-back failed.");
                if (Convert.ToInt32(backup.GetValue("Saved", 0)) != 1 ||
                    Convert.ToInt32(backup.GetValue("Had29", 0)) != 0 ||
                    Convert.ToInt32(backup.GetValue("OverlayIconFormatVersion", 0)) != OverlayIconFormatVersion ||
                    Convert.ToInt32(backup.GetValue("NeedsCacheRefresh", 0)) != 1)
                    throw new InvalidOperationException("Shortcut overlay isolated legacy backup values are incorrect.");

                if (await MigrateLegacyShortcutOverlayCoreAsync(machine, backup, iconPath, applyShellChanges: false, CancellationToken.None))
                    throw new InvalidOperationException("Shortcut overlay isolated repeat migration rewrote an already current overlay.");

                backup.SetValue("OverlayIconFormatVersion", 1, RegistryValueKind.DWord);
                backup.SetValue("NeedsCacheRefresh", 0, RegistryValueKind.DWord);
                if (!await MigrateLegacyShortcutOverlayCoreAsync(machine, backup, iconPath, applyShellChanges: false, CancellationToken.None))
                    throw new InvalidOperationException("Shortcut overlay isolated format upgrade was not reported.");
                if (Convert.ToInt32(backup.GetValue("OverlayIconFormatVersion", 0)) != OverlayIconFormatVersion ||
                    Convert.ToInt32(backup.GetValue("NeedsCacheRefresh", 0)) != 1)
                    throw new InvalidOperationException("Shortcut overlay isolated format upgrade read-back failed.");
            }
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { }
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
        }

        using (var leftoverMachine = Registry.CurrentUser.OpenSubKey(machinePath))
        using (var leftoverBackup = Registry.CurrentUser.OpenSubKey(backupPath))
        {
            if (leftoverMachine != null || leftoverBackup != null)
                throw new InvalidOperationException("Shortcut overlay isolated smoke left real keys behind.");
        }
        if (Directory.Exists(tempDir) || File.Exists(iconPath))
            throw new InvalidOperationException("Shortcut overlay isolated smoke left an icon file behind.");

        return "SHORTCUT_OVERLAY_PERSISTENCE_ISOLATED_SMOKE_OK writeReadback=true cleanup=true actualUserSettingsTouched=false shellRefreshSkipped=true";
    }
}
