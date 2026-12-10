using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{
    private static (string Name, string ImagePath)[] EnumerateThirdPartyAutoServices()
    {
        var list = new List<(string,string)>();
        if (RustNativeCore.TryGetAutoServiceRows() is { } nativeRows)
        {
            foreach (var row in nativeRows)
            {
                string lower = row.ImagePath.ToLowerInvariant();
                if (lower.Contains(@"\windows\system32") || lower.Contains("%systemroot%") || lower.Contains("svchost.exe")) continue;
                if (!string.IsNullOrWhiteSpace(row.ImagePath)) list.Add((row.Name, row.ImagePath));
            }
            return list.ToArray();
        }
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root == null) return Array.Empty<(string,string)>();
            foreach (string name in root.GetSubKeyNames())
            {
                using var s = root.OpenSubKey(name);
                if (Convert.ToInt32(s?.GetValue("Start") ?? -1, CultureInfo.InvariantCulture) != 2) continue;
                string img = s?.GetValue("ImagePath", "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                string lower = img.ToLowerInvariant();
                if (lower.Contains("\\windows\\system32") || lower.Contains("%systemroot%") || lower.Contains("svchost.exe")) continue;
                if (!string.IsNullOrWhiteSpace(img)) list.Add((name, img));
            }
        }
        catch { }
        return list.ToArray();
    }

    private static long DirectorySizeSafe(string path, int maxFiles)
    {
        try
        {
            if (!Directory.Exists(path)) return 0;
            long total = 0; int count = 0;
            foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
                if (++count >= maxFiles) break;
            }
            return total;
        }
        catch { return 0; }
    }

    private static bool TaskExecutableMissing(string taskPath)
    {
        try
        {
            string rel = taskPath.TrimStart('\\');
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks", rel);
            if (!File.Exists(file)) return false;
            string cmd;
            if (!RustNativeCore.TryReadTaskCommand(file, out cmd))
            {
                string xml = File.ReadAllText(file);
                int a = xml.IndexOf("<Command>", StringComparison.OrdinalIgnoreCase);
                int b = xml.IndexOf("</Command>", StringComparison.OrdinalIgnoreCase);
                if (a < 0 || b <= a) return false;
                cmd = System.Net.WebUtility.HtmlDecode(xml[(a + 9)..b]).Trim().Trim('"');
            }
            cmd = Environment.ExpandEnvironmentVariables(cmd);
            return Path.IsPathRooted(cmd) && !File.Exists(cmd);
        }
        catch { return false; }
    }

    private static async Task ApplyVendorServiceOnlyAsync(string service, CancellationToken token)
    {
        string old = QueryServiceStartMode(service);
        if (string.IsNullOrWhiteSpace(old)) return;
        BackupSimple("svc." + service, old);
        await SetServiceStartModeNativeAsync(service, "demand", token).ConfigureAwait(false);
    }

    private static async Task ApplyArmouryDownloadOnlyAsync(CancellationToken token)
    {
        string old = QueryServiceStartMode("ArmouryCrateDownloadTool");
        if (string.IsNullOrWhiteSpace(old)) return;
        BackupSimple("svc.ArmouryCrateDownloadTool", old);
        await TryStopVendorServiceNativeAsync("ArmouryCrateDownloadTool", token).ConfigureAwait(false);
        await SetServiceStartModeNativeAsync("ArmouryCrateDownloadTool", "disabled", token).ConfigureAwait(false);
    }

    private static async Task SetTaskEnabledByNameAsync(string name, bool enabled, CancellationToken token)
    {
        // Name lookup does not need task XML/startup-trigger parsing.
        var all = await new TaskSchedulerService().GetBasicAsync(false, token).ConfigureAwait(false);
        TaskInfo? item = all.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (item != null) await new TaskSchedulerService().SetEnabledAsync(item.Path, enabled, token).ConfigureAwait(false);
    }

    private static void ApplyContextMenuFinding(string name)
    {
        switch (name)
        {
            case "Terminal": ContextMenuService.SetTerminalHere(true); break;
            case "CMD": ContextMenuService.SetCmdHere(true); break;
            case "PowerShell": ContextMenuService.SetPowerShellHere(true); break;
            case "Admin PowerShell": ContextMenuService.SetAdminPowerShellHere(true); break;
            case "Admin Terminal": ContextMenuService.SetAdminTerminalHere(true); break;
            case "Copy path": ContextMenuService.SetCopyPath(true); break;
            case "SHA256": ContextMenuService.SetSha256(true); break;
            case "New empty file": ContextMenuService.SetNewEmptyFile(true); break;
            case "VS Code": ContextMenuService.SetVsCode(true); break;
            case "Advanced startup": ContextMenuService.SetAdvancedStartup(true); break;
            case "Restart Explorer": ContextMenuService.SetRestartExplorer(true); break;
            case "Task Manager": ContextMenuService.SetTaskManager(true); break;
            case "Device Manager": ContextMenuService.SetDeviceManager(true); break;
            case "Klasické menu": ContextMenuService.OptimizeContextMenuExperience(); break;
        }
    }

    private static string SanitizeTaskName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length > 60 ? name[..60] : name;
    }

    public static string ApplyFileDialogProfile()
    {
        BackupReg("filedlg.place0", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place0");
        BackupReg("filedlg.place1", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place1");
        BackupReg("filedlg.place2", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place2");
        BackupReg("filedlg.place3", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place3");
        BackupReg("filedlg.place4", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place4");
        string u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // Any of the five writes can fail after its predecessors landed; the scan
        // cache must reflect a partial profile, not the pre-apply one.
        try
        {
            SetString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place0", Path.Combine(u,"Desktop"));
            SetString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place1", Path.Combine(u,"Downloads"));
            SetString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place2", Path.Combine(u,"Projects"));
            SetString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place3", Path.Combine(u,"Documents"));
            SetString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Comdlg32\PlacesBar", "Place4", "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}");
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        var verify = ReadSnapshot();
        if (!verify.FileDialogProfileConfigured)
            throw new InvalidOperationException("File Dialog profil read-back nepotvrdil cílové rychlé položky.");
        return "Desktop • Downloads • Projects • Documents • This PC • read-back OK";
    }

    public static void ClearFileDialogHistory()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32", writable:true);
        if (root == null) return;
        string[] targets = {"OpenSavePidlMRU","LastVisitedPidlMRU","LastVisitedPidlMRULegacy"};
        var errors = new List<Exception>();
        foreach (var n in targets)
        {
            try { root.DeleteSubKeyTree(n, false); }
            catch (Exception ex) { errors.Add(new InvalidOperationException($"Nelze odstranit {n}.", ex)); }
        }
        foreach (var n in targets)
        {
            using var verify = root.OpenSubKey(n);
            if (verify != null)
                errors.Add(new InvalidOperationException($"Historie {n} po smazání stále existuje."));
        }
        // A partially deleted history still changes what the scan reports, so the
        // cache is dropped before the completeness verdict throws.
        InvalidateAdaptiveScanCache();
        if (errors.Count > 0)
            throw new AggregateException("Historii Otevřít/Uložit se nepodařilo kompletně vyčistit.", errors);
    }

    public static (int Stale, int Duplicates) ReadShellHandlerCounts()
    {
        var rows = RustNativeCore.TryGetShellHandlerRows();
        if (rows is null)
            return (CountStaleShellHandlers(), CountDuplicateShellHandlerRegistrations());

        int stale = 0;
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            counts.TryGetValue(row.Clsid, out int count);
            counts[row.Clsid] = count + 1;
            string path = Environment.ExpandEnvironmentVariables(row.Path ?? "");
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) && !File.Exists(path))
                stale++;
        }
        return (stale, counts.Count(x => x.Value > 1));
    }

    public static int CountStaleShellHandlers()
    {
        int count = 0;
        foreach (var root in new[]{@"*\shellex\ContextMenuHandlers",@"Directory\shellex\ContextMenuHandlers",@"Directory\Background\shellex\ContextMenuHandlers",@"Folder\shellex\ContextMenuHandlers"})
        {
            using var key = Registry.ClassesRoot.OpenSubKey(root);
            if (key == null) continue;
            foreach (var name in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(name);
                string clsid = (h?.GetValue(null)?.ToString() ?? "").Trim();
                if (string.IsNullOrWhiteSpace(clsid)) continue;
                using var c = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + clsid + @"\InprocServer32");
                string path = Environment.ExpandEnvironmentVariables(c?.GetValue(null)?.ToString() ?? "");
                if (!string.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path) && !File.Exists(path)) count++;
            }
        }
        return count;
    }


    public static int CountDuplicateShellHandlerRegistrations()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[]{@"*\shellex\ContextMenuHandlers",@"Directory\shellex\ContextMenuHandlers",@"Directory\Background\shellex\ContextMenuHandlers",@"Folder\shellex\ContextMenuHandlers"})
        {
            using var key = Registry.ClassesRoot.OpenSubKey(root);
            if (key == null) continue;
            foreach (var name in key.GetSubKeyNames())
            {
                using var h = key.OpenSubKey(name);
                string clsid = (h?.GetValue(null)?.ToString() ?? "").Trim();
                if (string.IsNullOrWhiteSpace(clsid)) continue;
                counts.TryGetValue(clsid, out int count);
                counts[clsid] = count + 1;
            }
        }
        return counts.Count(x => x.Value > 1);
    }

    public static async Task ApplyStartupProfileAsync(CancellationToken token)
    {
        // A lost worker answer or a failed task delete follows writes that may
        // have landed; the scan cache must not keep vouching for them.
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-startup-apply", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
                return;
            }

            BackupReg("startup.delay", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
            SetDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
            await DeleteTaskAsync("WindowsModernizer - Spotify delayed", token);
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
    }


}
