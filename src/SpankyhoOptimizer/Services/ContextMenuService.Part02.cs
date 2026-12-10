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
        try
        {
            if (!enabled) Registry.CurrentUser.DeleteSubKeyTree(path, false);
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(path);
                k?.SetValue(null, label, RegistryValueKind.String);
                k?.SetValue("MUIVerb", label, RegistryValueKind.String);
                k?.DeleteValue("Extended", false);
                if (elevated) k?.SetValue("HasLUAShield", "", RegistryValueKind.String);
                else k?.DeleteValue("HasLUAShield", false);
                using var cmd = Registry.CurrentUser.CreateSubKey(path + @"\command");
                cmd?.SetValue(null, command, RegistryValueKind.String);
            }
            if (CommandEnabledAt(path) != enabled) throw new InvalidOperationException("Read-back položky kontextového menu nesouhlasí.");
        }
        catch
        {
            if (!before) Registry.CurrentUser.DeleteSubKeyTree(path, false);
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(path);
                k?.SetValue(null, label, RegistryValueKind.String);
                k?.SetValue("MUIVerb", label, RegistryValueKind.String);
                k?.DeleteValue("Extended", false);
                if (elevated) k?.SetValue("HasLUAShield", "", RegistryValueKind.String);
                else k?.DeleteValue("HasLUAShield", false);
                using var cmd = Registry.CurrentUser.CreateSubKey(path + @"\command");
                cmd?.SetValue(null, command, RegistryValueKind.String);
            }
            throw;
        }
    }

    // Exercise the real HKCU enable/disable/read-back helpers in a unique
    // app-owned test key. Never touch real Explorer/system menu paths.
    internal static string RunIsolatedPersistenceSmoke()
    {
        string root = @"Software\SpankyhoOptimizer\ContextMenuSmoke-" + Guid.NewGuid().ToString("N");
        string commandPath = root + @"\Command";
        string classicPath = root + @"\Classic";
        try
        {
            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", true);
            if (!CommandEnabledAt(commandPath))
                throw new InvalidOperationException("Context menu isolated command enable read-back failed.");
            using (var key = Registry.CurrentUser.OpenSubKey(commandPath))
            {
                if (!string.Equals(key?.GetValue("MUIVerb") as string, "Spanky smoke", StringComparison.Ordinal) ||
                    key?.GetValue("HasLUAShield") != null)
                    throw new InvalidOperationException("Context menu isolated command values are incorrect.");
            }
            using (var cmd = Registry.CurrentUser.OpenSubKey(commandPath + @"\command"))
            {
                if (!string.Equals(cmd?.GetValue(null) as string, "cmd.exe /c exit 0", StringComparison.Ordinal))
                    throw new InvalidOperationException("Context menu isolated command payload is incorrect.");
            }

            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", false);
            if (CommandEnabledAt(commandPath))
                throw new InvalidOperationException("Context menu isolated command disable read-back failed.");

            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", true, elevated: true);
            using (var key = Registry.CurrentUser.OpenSubKey(commandPath))
            {
                if (key?.GetValue("HasLUAShield") == null)
                    throw new InvalidOperationException("Context menu isolated elevated command marker is missing.");
            }
            SetCommandAt(commandPath, "Spanky smoke", "cmd.exe /c exit 0", false);

            SetClassicMenuAt(classicPath, true);
            if (!ClassicMenuEnabledAt(classicPath))
                throw new InvalidOperationException("Context menu isolated classic enable read-back failed.");
            SetClassicMenuAt(classicPath, false);
            if (ClassicMenuEnabledAt(classicPath))
                throw new InvalidOperationException("Context menu isolated classic disable read-back failed.");

            using (var leftoverCommand = Registry.CurrentUser.OpenSubKey(commandPath))
            using (var leftoverClassic = Registry.CurrentUser.OpenSubKey(classicPath))
            {
                if (leftoverCommand != null || leftoverClassic != null)
                    throw new InvalidOperationException("Context menu isolated smoke left real keys behind.");
            }

            return "CONTEXT_MENU_PERSISTENCE_ISOLATED_SMOKE_OK writeReadback=true cleanup=true actualUserSettingsTouched=false";
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { }
        }
    }

    public static Task<IReadOnlyList<ContextHandlerInfo>> GetHandlersAsync() => Task.Run(() =>
    {
        var list = new List<ContextHandlerInfo>();
        IReadOnlyList<RustNativeCore.ContextMenuHandlerRow>? native =
            RustNativeCore.TryGetContextMenuHandlers();
        if (native is not null)
        {
            string[] locations = { "Soubory", "Složky", "Pozadí složky" };
            foreach (RustNativeCore.ContextMenuHandlerRow row in native)
                list.Add(new ContextHandlerInfo(row.Name, row.Clsid, locations[row.Location], row.Enabled));
        }
        else
        {
            var roots = new[]
            {
                (Registry.ClassesRoot, @"*\shellex\ContextMenuHandlers", "Soubory"),
                (Registry.ClassesRoot, @"Directory\shellex\ContextMenuHandlers", "Složky"),
                (Registry.ClassesRoot, @"Directory\Background\shellex\ContextMenuHandlers", "Pozadí složky")
            };
            using var blocked = Registry.CurrentUser.OpenSubKey(BlockedPath);
            foreach (var root in roots)
            {
                using var parent = root.Item1.OpenSubKey(root.Item2);
                if (parent == null) continue;
                foreach (string name in parent.GetSubKeyNames())
                {
                    using var k = parent.OpenSubKey(name);
                    string clsid = (k?.GetValue(null)?.ToString() ?? name).Trim();
                    if (!clsid.StartsWith('{')) continue;
                    bool enabled = blocked?.GetValue(clsid) == null;
                    list.Add(new ContextHandlerInfo(name, clsid, root.Item3, enabled));
                }
            }
        }
        // Deduplikace a řazení podle aktuální kultury zůstávají v prezentované vrstvě.
        return (IReadOnlyList<ContextHandlerInfo>)list.GroupBy(x => x.Clsid, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(x => x.Name).ToList();
    });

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
        return new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
        {
            ["Klasické menu"] = ClassicMenuEnabled(),
            ["Terminal"] = TerminalHereEnabled(),
            ["CMD"] = CmdHereEnabled(),
            ["PowerShell"] = PowerShellHereEnabled(),
            ["Admin PowerShell"] = AdminPowerShellHereEnabled(),
            ["Admin Terminal"] = AdminTerminalHereEnabled(),
            ["Notepad"] = NotepadEnabled(),
            ["Copy path"] = CopyPathEnabled(),
            ["Take Ownership"] = TakeOwnershipEnabled(),
            ["SHA256"] = Sha256Enabled(),
            ["New empty file"] = NewEmptyFileEnabled(),
            ["VS Code"] = VsCodeEnabled(),
            ["Advanced startup"] = AdvancedStartupEnabled(),
            ["Restart Explorer"] = RestartExplorerEnabled(),
            ["Task Manager"] = TaskManagerEnabled(),
            ["Device Manager"] = DeviceManagerEnabled()
        };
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
