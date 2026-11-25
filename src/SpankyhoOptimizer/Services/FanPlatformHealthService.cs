using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;

namespace SpankyhoOptimizer.Services;

public sealed record FanPlatformHealth(
    bool PawnIoInstalled,
    bool PawnIoRunning,
    bool LConnectRunning,
    string LConnectDetails);

public static class FanPlatformHealthService
{
    public static FanPlatformHealth Read()
    {
        IReadOnlyDictionary<string, ServiceControllerStatus>? services =
            RustNativeCore.TryGetServiceStatuses(new[] { "LConnectService", "LConnectServiceWatcher" }) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        IReadOnlyDictionary<string, ServiceControllerStatus>? drivers =
            RustNativeCore.TryGetDriverStatusSnapshot();
        if (services is null || drivers is null)
            return new FanPlatformHealth(false, false, false, "Unknown");

        bool pawnInstalled = drivers.TryGetValue("PawnIO", out ServiceControllerStatus pawnState);
        bool pawnRunning = pawnInstalled && pawnState == ServiceControllerStatus.Running;

        var matches = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool processInventoryAvailable = false;
        try
        {
            IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>? native =
                RustNativeCore.TryGetProcessSnapshot(includeCounters: false);
            if (native is not null)
            {
                processInventoryAvailable = true;
                foreach (var process in native)
                {
                    string name = process.Name;
                    if (name.Contains("L-Connect", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("LConnect", StringComparison.OrdinalIgnoreCase))
                        matches.Add(name);
                }
            }
        }
        catch { }
        if (!processInventoryAvailable)
            return new FanPlatformHealth(pawnInstalled, pawnRunning, false, "Unknown");
        string[] names = matches.ToArray();

        bool serviceRunning = IsRunningOrStarting(services, "LConnectService") ||
                              IsRunningOrStarting(services, "LConnectServiceWatcher");
        bool lconnect = names.Length > 0 || serviceRunning;
        string details = names.Length > 0 ? string.Join(", ", names) : serviceRunning ? "L-Connect service" : string.Empty;

        return new FanPlatformHealth(pawnInstalled, pawnRunning, lconnect, details);
    }

    public static string StopLConnectBestEffort()
    {
        int killed = 0;
        ProcessSnapshotCleanup.Inspect(Process.GetProcesses, processes =>
        {
            foreach (Process process in processes)
            {
                try
                {
                    string name = process.ProcessName;
                    if (!name.Contains("L-Connect", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("LConnect", StringComparison.OrdinalIgnoreCase))
                        continue;
                    process.Kill(true);
                    killed++;
                }
                catch { }
            }
            return true;
        });

        int stopped = 0;
        foreach (string serviceName in new[] { "LConnectServiceWatcher", "LConnectService" })
        {
            try
            {
                using var service = new ServiceController(serviceName);
                if (service.Status == ServiceControllerStatus.Stopped) continue;
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(3));
                stopped++;
            }
            catch { }
        }

        return $"L-Connect: ukončené procesy {killed}, zastavené služby {stopped}";
    }

    private static bool IsRunningOrStarting(
        IReadOnlyDictionary<string, ServiceControllerStatus> services, string name) =>
        services.TryGetValue(name, out ServiceControllerStatus status) &&
        status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
}
