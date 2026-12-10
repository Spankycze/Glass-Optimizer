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
    private static async Task StageRunEntryAsync(string runName,string taskName,int delay,CancellationToken token)
    {
        using var run=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);
        string? cmd=run?.GetValue(runName)?.ToString();
        var b=LoadBackup(); if(!b.Values.ContainsKey("run."+runName)){b.Values["run."+runName]=cmd;SaveBackup(b);}
        if(string.IsNullOrWhiteSpace(cmd)) return;
        string delayText = $"0000:{delay:00}";
        string safeCommand = cmd.Replace("\"", "\\\"");
        string taskArgs = $"/Create /TN \"{taskName}\" /TR \"{safeCommand}\" /SC ONLOGON /DELAY {delayText} /F";
        var result = await RunAsync("schtasks.exe", taskArgs, token, true);
        if (result.ExitCode == 0) run?.DeleteValue(runName,false);
    }

    private static bool IsVendorServiceName(string name) =>
        name.Equals("asus", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("AsusROGLSLService", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("ArmouryCrateDownloadTool", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("GoogleUpdaterService", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("GoogleUpdaterInternalService", StringComparison.OrdinalIgnoreCase);

    private static RustNativeCore.ModernizerServiceState ReadModernizerServices()
    {
        var native = RustNativeCore.TryGetModernizerServiceState();
        if (native.HasValue) return native.Value;
        string[] names = GetVendorServiceNames();
        return new RustNativeCore.ModernizerServiceState(
            QueryServiceStartMode("lltdio").Equals("DEMAND_START", StringComparison.OrdinalIgnoreCase),
            ServiceExists("ArmouryCrateDownloadTool"),
            QueryServiceStartMode("ArmouryCrateDownloadTool").Equals("DISABLED", StringComparison.OrdinalIgnoreCase),
            names.Length,
            names.Count(s => QueryServiceStartMode(s) == "DEMAND_START"));
    }

    private static string[] GetVendorServiceNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string fixedName in new[] { "asus", "AsusROGLSLService" })
            if (ServiceExists(fixedName)) names.Add(fixedName);
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root != null)
            {
                foreach (string name in root.GetSubKeyNames())
                {
                    if (name.StartsWith("GoogleUpdaterService", StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith("GoogleUpdaterInternalService", StringComparison.OrdinalIgnoreCase))
                        names.Add(name);
                }
            }
        }
        catch { }
        return names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool ServiceExists(string name)
    {
        try { using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name); return key != null; }
        catch { return false; }
    }

    private static ActiveNetworkAdapter? ReadActiveNetworkAdapter()
    {
        var native = RustNativeCore.TryGetNetworkAdapterSnapshot();
        if (native != null)
        {
            var candidates = native
                .Where(x => x.Status == 1 && x.Type != 24)
                .Select(x => (Row: x, Speed: x.Speed > long.MaxValue ? -1L : (long)x.Speed))
                .ToArray();
            if (candidates.Length > 0)
            {
                var fastest = candidates.MaxBy(x => x.Speed);
                if (candidates.Count(x => x.Speed == fastest.Speed) == 1)
                {
                    uint nativeMtu = fastest.Row.Mtu;
                    return new ActiveNetworkAdapter(fastest.Row.Id,
                        fastest.Row.Ipv4Index == 0 || nativeMtu > int.MaxValue ? null : (int)nativeMtu);
                }
            }
        }

        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(n => n.Speed)
            .FirstOrDefault();
        if (nic == null) return null;
        int? mtu;
        try { mtu = nic.GetIPProperties().GetIPv4Properties()?.Mtu; }
        catch { mtu = null; }
        return new ActiveNetworkAdapter(nic.Id, mtu);
    }

    private static bool HasRssOverrides(ActiveNetworkAdapter? activeAdapter)
    {
        if (activeAdapter == null) return false;
        var p = FindNicClassPath(activeAdapter.Value.Id.Trim('{','}').ToLowerInvariant());
        if (p == null) return false;
        using var k = Registry.LocalMachine.OpenSubKey(p);
        return RssOverrideNames.Any(n => k?.GetValue(n) != null);
    }

    private static int? ReadActiveMtu()
    {
        try { return ReadActiveNetworkAdapter()?.Mtu; }
        catch { return null; }
    }

    private static bool TaskExists(string name)
    {
        try
        {
            string rel = name.TrimStart('\\').Replace('/', '\\');
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks", rel);
            return File.Exists(path);
        }
        catch { return false; }
    }


}
