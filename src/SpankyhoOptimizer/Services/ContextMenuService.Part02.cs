using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ContextMenuService
{
    public static void SetTakeOwnership(bool enabled)
    {
        SetCommand(TakePath, "Převzít vlastnictví", "cmd.exe /c takeown /f \"%1\" && icacls \"%1\" /grant *S-1-5-32-544:F", enabled, true);
    }

    public static void SetSha256(bool enabled)
    {
        SetCommand(HashPath, "SHA256 hash", enabled ? NativeContextCommand("--context-sha256", "%1") : string.Empty, enabled);
    }

    public static void SetNewEmptyFile(bool enabled) => SetCommand(NewFilePath, "Nový prázdný soubor", enabled ? NativeContextCommand("--context-new-file", "%V") : string.Empty, enabled);

    public static void SetVsCode(bool enabled)
    {
        string? code = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        string userCode = string.IsNullOrWhiteSpace(code) ? string.Empty : System.IO.Path.Combine(code, "Programs", "Microsoft VS Code", "Code.exe");
        string exe = System.IO.File.Exists(userCode) ? userCode : "code.exe";
        SetCommand(VsCodePath, "Otevřít ve VS Code", $"\"{exe}\" \"%V\"", enabled);
    }

    public static void SetAdvancedStartup(bool enabled)
    {
        if (enabled) EnsureHoverMenuRoots();
        SetCommand(AdvancedStartupPath, "Pokročilé spuštění",
            enabled ? NativeContextCommand("--context-advanced-startup") : string.Empty, enabled, true);
    }

    public static void SetRestartExplorer(bool enabled)
    {
        if (enabled) EnsureHoverMenuRoots();
        SetCommand(RestartExplorerPath, "Restartovat Explorer",
            "cmd.exe /c taskkill /f /im explorer.exe & start explorer.exe", enabled, true);
    }

    public static void SetTaskManager(bool enabled)
    {
        if (enabled) EnsureHoverMenuRoots();
        SetCommand(TaskManagerPath, "Správce úloh", "taskmgr.exe", enabled);
    }

    public static void SetDeviceManager(bool enabled)
    {
        if (enabled) EnsureHoverMenuRoots();
        SetCommand(DeviceManagerPath, "Správce zařízení", "mmc.exe devmgmt.msc", enabled, true);
    }

    private static void SetCommand(string path, string label, string command, bool enabled, bool elevated = false)
        => SetCommandAt(path, label, command, enabled, elevated);

    private static void SetCommandAt(string path, string label, string command, bool enabled, bool elevated = false)
    {
        bool before = CommandEnabledAt(path);
        SetCommandAtPhase(path, label, command, enabled, elevated, before);
    }

    // Exercise the real HKCU enable/disable/read-back helpers in a unique
    // app-owned test key. Never touch real Explorer/system menu paths.
    internal static string RunIsolatedPersistenceSmoke()
    {
        string root = @"Software\SpankyhoOptimizer\ContextMenuSmoke-" + Guid.NewGuid().ToString("N");
        string commandPath = root + @"\Command";
        string classicPath = root + @"\Classic";
        return RunIsolatedPersistenceSmokePhase(root, commandPath, classicPath);
    }

    public static Task<IReadOnlyList<ContextHandlerInfo>> GetHandlersAsync() => Task.Run(() => GetHandlersPhase());

    public static void SetHandlerEnabled(string clsid, bool enabled)
    {
        bool before = IsHandlerEnabled(clsid);
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(BlockedPath);
            if (enabled) k?.DeleteValue(clsid, false); else k?.SetValue(clsid, "", RegistryValueKind.String);
            if (IsHandlerEnabled(clsid) != enabled) throw new InvalidOperationException("Read-back shell handleru nesouhlasí: " + clsid);
        }
        catch
        {
            using var k = Registry.CurrentUser.CreateSubKey(BlockedPath);
            if (before) k?.DeleteValue(clsid, false); else k?.SetValue(clsid, "", RegistryValueKind.String);
            throw;
        }
    }

    public static bool IsHandlerEnabled(string clsid)
    {
        if (RustNativeCore.TryContextMenuIsHandlerEnabled(clsid, out bool enabled))
            return enabled;
        using var k = Registry.CurrentUser.OpenSubKey(BlockedPath);
        return k?.GetValue(clsid) == null;
    }

    public static IReadOnlyDictionary<string, bool> ReadOurEntryStates()
    {
        if (RustNativeCore.TryProbeContextMenuEntries(out uint mask))
        {
            return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            {
                ["Klasické menu"] = (mask & (1u << 0)) != 0,
                ["Terminal"] = (mask & (1u << 1)) != 0,
                ["CMD"] = (mask & (1u << 2)) != 0,
                ["PowerShell"] = (mask & (1u << 3)) != 0,
                ["Admin PowerShell"] = (mask & (1u << 4)) != 0,
                ["Admin Terminal"] = (mask & (1u << 5)) != 0,
                ["Notepad"] = (mask & (1u << 6)) != 0,
                ["Copy path"] = (mask & (1u << 7)) != 0,
                ["Take Ownership"] = (mask & (1u << 8)) != 0,
                ["SHA256"] = (mask & (1u << 9)) != 0,
                ["New empty file"] = (mask & (1u << 10)) != 0,
                ["VS Code"] = (mask & (1u << 11)) != 0,
                ["Advanced startup"] = (mask & (1u << 12)) != 0,
                ["Restart Explorer"] = (mask & (1u << 13)) != 0,
                ["Task Manager"] = (mask & (1u << 14)) != 0,
                ["Device Manager"] = (mask & (1u << 15)) != 0
            };
        }
        return ReadOurEntryStatesPhase();
    }

    public static void RestoreOurEntries()
    {
        Registry.CurrentUser.DeleteSubKeyTree(ClassicClsid, false);
        Registry.CurrentUser.DeleteSubKeyTree(TerminalPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(CmdPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(PowerShellPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(AdminPowerShellPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(AdminTerminalPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(NotepadPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(CopyPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(TakePath, false);
        Registry.CurrentUser.DeleteSubKeyTree(HashPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(NewFilePath, false);
        Registry.CurrentUser.DeleteSubKeyTree(VsCodePath, false);
        Registry.CurrentUser.DeleteSubKeyTree(AdvancedStartupPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(RestartExplorerPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(TaskManagerPath, false);
        Registry.CurrentUser.DeleteSubKeyTree(DeviceManagerPath, false);
        if (ClassicMenuEnabled() || TerminalHereEnabled() || CmdHereEnabled() || PowerShellHereEnabled() ||
            AdminPowerShellHereEnabled() || AdminTerminalHereEnabled() || NotepadEnabled() || CopyPathEnabled() || TakeOwnershipEnabled() ||
            Sha256Enabled() || NewEmptyFileEnabled() || VsCodeEnabled() || AdvancedStartupEnabled() || RestartExplorerEnabled() ||
            TaskManagerEnabled() || DeviceManagerEnabled())
            throw new InvalidOperationException("Obnova kontextového menu nebyla potvrzena read-backem.");
    }
}
