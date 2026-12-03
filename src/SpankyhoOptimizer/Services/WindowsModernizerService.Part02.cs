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

    public static async Task RestoreStartupProfileAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-startup-restore", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
            }
            else
            {
                RestoreReg("startup.delay");
                var localBackup = LoadBackup();
                await DeleteTaskAsync("WindowsModernizer - Spotify delayed", token);
                if (localBackup.Values.TryGetValue("run.Spotify", out var cmd))
                {
                    using var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                    if (cmd == null) k?.DeleteValue("Spotify", false); else k?.SetValue("Spotify", cmd, RegistryValueKind.String);
                }
            }
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        var b = LoadBackup();
        if (!RegistryBackupMatches("startup.delay"))
            throw new InvalidOperationException("Startup restore read-back nepotvrdil původní StartupDelayInMSec.");
        if (TaskExists("WindowsModernizer - Spotify delayed"))
            throw new InvalidOperationException("Startup restore read-back našel zbylou Spotify delayed task.");
        if (b.Values.TryGetValue("run.Spotify", out var expectedRun))
        {
            string? actualRun = ReadString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Spotify");
            if (!string.Equals(actualRun, expectedRun, StringComparison.Ordinal))
                throw new InvalidOperationException("Startup restore read-back nepotvrdil původní Spotify Run hodnotu.");
        }
    }

    public static async Task ApplySystemMaintenanceAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-maintenance-apply", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
                return;
            }

            BackupReg("maint.disabled", RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled");
            SetDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 0);
            BackupSimple("svc.lltdio", QueryServiceStartMode("lltdio"));
            await SetServiceStartModeNativeAsync("lltdio", "demand", token);
        }
        finally
        {
            // The maintenance-disabled write and the lltdio change can land
            // before a later step throws or a worker answer is lost.
            InvalidateAdaptiveScanCache();
        }
    }

    public static async Task RestoreSystemMaintenanceAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-maintenance-restore", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
            }
            else
            {
                RestoreReg("maint.disabled");
                var localBackup = LoadBackup();
                if (localBackup.Values.TryGetValue("svc.lltdio", out var mode) && !string.IsNullOrWhiteSpace(mode))
                    await SetServiceStartModeNativeAsync("lltdio", ScMode(mode), token);
            }
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        var b = LoadBackup();
        if (!RegistryBackupMatches("maint.disabled"))
            throw new InvalidOperationException("System Maintenance restore read-back nepotvrdil původní MaintenanceDisabled.");
        if (b.Values.TryGetValue("svc.lltdio", out var expectedMode) && !string.IsNullOrWhiteSpace(expectedMode) &&
            !QueryServiceStartMode("lltdio").Equals(expectedMode, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("System Maintenance restore read-back nepotvrdil původní lltdio start mode.");
    }

    public static async Task ApplyVendorIdleAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-vendor-apply", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
                return;
            }

            foreach (var s in GetVendorServiceNames())
            {
                string old = QueryServiceStartMode(s);
                if (!string.IsNullOrWhiteSpace(old))
                {
                    BackupSimple("svc."+s, old);
                    await SetServiceStartModeNativeAsync(s, "demand", token);
                }
            }
            string arm = QueryServiceStartMode("ArmouryCrateDownloadTool");
            if (!string.IsNullOrWhiteSpace(arm))
            {
                BackupSimple("svc.ArmouryCrateDownloadTool", arm);
                await TryStopVendorServiceNativeAsync("ArmouryCrateDownloadTool", token);
                await SetServiceStartModeNativeAsync("ArmouryCrateDownloadTool", "disabled", token);
            }
            bool? p508Enabled = ReadTaskEnabledState(@"\ASUS\P508PowerAgent_sdk");
            BackupSimple("task.P508PowerAgent_sdk", TaskExists(@"\ASUS\P508PowerAgent_sdk") ? "1":"0");
            BackupSimple("task.P508PowerAgent_sdk.enabled", p508Enabled.HasValue ? (p508Enabled.Value ? "1" : "0") : null);
            await SetTaskEnabledAsync(@"\ASUS\P508PowerAgent_sdk", false, token);
        }
        finally
        {
            // Service start-mode changes land one by one; a cancel in the middle
            // leaves several of them applied and the scan cache stale.
            InvalidateAdaptiveScanCache();
        }
    }

    public static async Task RestoreVendorIdleAsync(CancellationToken token)
    {
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                await WorkerClientService.RunAsync<WorkerAck>("modernizer-vendor-restore", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
            }
            else
            {
                var localBackup = LoadBackup();
                var localServiceKeys = localBackup.Values.Keys
                    .Where(k => k.StartsWith("svc.", StringComparison.OrdinalIgnoreCase))
                    .Select(k => k["svc.".Length..])
                    .Where(IsVendorServiceName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                foreach (var s in localServiceKeys)
                    if (localBackup.Values.TryGetValue("svc."+s, out var m) && !string.IsNullOrWhiteSpace(m))
                        await SetServiceStartModeNativeAsync(s, ScMode(m), token);
                if (localBackup.Values.TryGetValue("task.P508PowerAgent_sdk.enabled", out var enabledBackup) && enabledBackup != null)
                    await SetTaskEnabledAsync(@"\ASUS\P508PowerAgent_sdk", enabledBackup == "1", token);
                else if (localBackup.Values.TryGetValue("task.P508PowerAgent_sdk", out var was) && was=="1")
                    await SetTaskEnabledAsync(@"\ASUS\P508PowerAgent_sdk", true, token);
            }
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        var b = LoadBackup();
        var serviceKeys = b.Values.Keys
            .Where(k => k.StartsWith("svc.", StringComparison.OrdinalIgnoreCase))
            .Select(k => k["svc.".Length..])
            .Where(IsVendorServiceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string[] mismatched = serviceKeys.Where(s =>
            b.Values.TryGetValue("svc."+s, out var expected) && !string.IsNullOrWhiteSpace(expected) &&
            !QueryServiceStartMode(s).Equals(expected, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (mismatched.Length > 0)
            throw new InvalidOperationException("Vendor restore read-back mismatch: " + string.Join(", ", mismatched));
        if (b.Values.TryGetValue("task.P508PowerAgent_sdk.enabled", out var expectedTask) && expectedTask != null)
        {
            bool? actualTask = ReadTaskEnabledState(@"\ASUS\P508PowerAgent_sdk");
            if (!actualTask.HasValue || actualTask.Value != (expectedTask == "1"))
                throw new InvalidOperationException("Vendor restore read-back nepotvrdil původní stav P508PowerAgent tasku.");
        }
    }

    public static async Task<int> OptimizeNetworkAsync(CancellationToken token)
    {
        // RSS value deletions and a persistent MTU commit can precede a throw or
        // a lost worker answer; whenever this method leaves, the scan cache goes.
        try
        {
            if (ShouldBrokerPrivilegedMutation)
            {
                int result = await WorkerClientService.RunAsync<int>("modernizer-network-optimize", timeout: TimeSpan.FromMinutes(3), token: token).ConfigureAwait(false);
                InvalidateAdaptiveScanCache();
                return result;
            }

            var nic = NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.OperationalStatus==OperationalStatus.Up)
                .OrderByDescending(n=>n.Speed).FirstOrDefault() ?? throw new InvalidOperationException("Aktivní síťový adaptér nebyl nalezen.");
            string name = nic.Name;
            int oldMtu = ReadActiveMtu() ?? 1500;
            BackupSimple("network.mtu", oldMtu.ToString(CultureInfo.InvariantCulture));
            BackupSimple("network.mtu.adapter", name);
            string guid = nic.Id.Trim('{','}').ToLowerInvariant();
            string classPath = FindNicClassPath(guid) ?? throw new InvalidOperationException("NIC class registry key nebyl nalezen.");
            foreach (var n in new[]{"*RssBaseProcGroup","*RssBaseProcNumber","*RSSMaxProcGroup","*RssMaxProcNumber"})
            {
                BackupReg("network."+n, RegistryHive.LocalMachine, classPath, n);
                DeleteValue(RegistryHive.LocalMachine, classPath, n);
            }
            string gw = nic.GetIPProperties().GatewayAddresses.FirstOrDefault(x=>x.Address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)?.Address.ToString() ?? "1.1.1.1";
            uint mtuInterfaceIndex = Ipv4InterfaceIndex(nic);
            bool committed = false;
            try
            {
                foreach (int mtu in new[]{1500,1492,1488})
                {
                    if (!await TrySetActiveMtuAsync(mtuInterfaceIndex, name, mtu, token))
                        continue;
                    bool g = await ProbeDfMtuAsync(gw, mtu, token);
                    bool i = await ProbeDfMtuAsync("1.1.1.1", mtu, token);
                    if (g && i)
                    {
                        await RunAsync("netsh.exe", $"interface ipv4 set subinterface \"{name}\" mtu={mtu} store=persistent", token);
                        committed = true;
                        InvalidateAdaptiveScanCache();
                        return mtu;
                    }
                }
            }
            finally
            {
                // Cancel/exception/no candidate: restore the original active MTU with a non-cancelled token.
                if (!committed)
                    await TrySetActiveMtuAsync(mtuInterfaceIndex, name, oldMtu, CancellationToken.None);
            }
            InvalidateAdaptiveScanCache();
            return oldMtu;
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
    }

    private static uint Ipv4InterfaceIndex(NetworkInterface nic)
    {
        try { return (uint)(nic.GetIPProperties().GetIPv4Properties()?.Index ?? 0); }
        catch { return 0; }
    }

    private static async Task<bool> TrySetActiveMtuAsync(uint interfaceIndex, string name, int mtu, CancellationToken token)
    {
        await RunAsync("netsh.exe", $"interface ipv4 set subinterface \"{name}\" mtu={mtu} store=active", token, true);
        return await ActiveMtuReachedAsync(interfaceIndex, mtu, token);
    }

    private static bool ActiveMtuMatches(uint interfaceIndex, int mtu) =>
        interfaceIndex != 0 && RustNativeCore.TryGetInterfaceMtu(interfaceIndex, 2, out uint readback) && readback == (uint)mtu;

    private static async Task<bool> ActiveMtuReachedAsync(uint interfaceIndex, int mtu, CancellationToken token)
    {
        // Bez indexu není co číst – chovej se jako dosud a nech zápis projít bez ověření.
        if (interfaceIndex == 0 || ActiveMtuMatches(interfaceIndex, mtu)) return true;
        foreach (int delay in new[]{80, 180, 350})
        {
            await Task.Delay(delay, token).ConfigureAwait(false);
            if (ActiveMtuMatches(interfaceIndex, mtu)) return true;
        }
        return false;
    }

    private static async Task<bool> ProbeDfMtuAsync(string host, int mtu, CancellationToken token)
    {
        if (RustNativeCore.IsAvailable && mtu is >= 576 and <= 1500 &&
            System.Net.IPAddress.TryParse(host, out var ip) &&
            ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            uint destination = BitConverter.ToUInt32(ip.GetAddressBytes());
            ushort payload = checked((ushort)(mtu - 28));
            bool native = false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool? verdict = await DfEchoAsync(destination, payload, token);
                if (!verdict.HasValue)
                    break;
                native = true;
                if (verdict.Value)
                    return true;
            }
            if (native)
                return false;
        }
        return await PingDfAsync(host, mtu, token);
    }

    private static async Task<bool?> DfEchoAsync(uint destination, ushort payload, CancellationToken token)
    {
        try
        {
            return await Task.Run(
                () => RustNativeCore.TryIpv4DfEcho(destination, payload, 1200, out bool success) ? success : (bool?)null,
                CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
        }
        catch (TimeoutException) { return null; }
    }
}
