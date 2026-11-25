using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record SelfDiagnosticItem(string Name, bool Ok, string Detail);
public sealed record SelfDiagnosticReport(DateTime TimeUtc, IReadOnlyList<SelfDiagnosticItem> Items)
{
    public bool Healthy => Items.All(x => x.Ok);
}

public static class SelfDiagnosticsService
{
    internal static async Task<SelfDiagnosticReport> RunLocalAsync(CancellationToken token)
    {
        var items = new List<SelfDiagnosticItem>();
        items.Add(new("Windows", OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041), Environment.OSVersion.VersionString));
        items.Add(new(".NET", Environment.Version.Major >= 10, Environment.Version.ToString()));
        string winAppRuntime = Path.Combine(AppContext.BaseDirectory, "Microsoft.WindowsAppRuntime.dll");
        items.Add(new("Windows App Runtime", File.Exists(winAppRuntime), File.Exists(winAppRuntime) ? "Runtime inicializován" : "Microsoft.WindowsAppRuntime.dll chybí"));

        token.ThrowIfCancellationRequested();
        string[] serviceNames = ["Schedule", "Winmgmt", "RpcSs"];
        IReadOnlyDictionary<string, ServiceControllerStatus>? services =
            RustNativeCore.TryGetServiceStatuses(serviceNames) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        items.Add(CheckService(services, serviceNames[0], "Task Scheduler"));
        items.Add(CheckService(services, serviceNames[1], "WMI"));
        items.Add(CheckService(services, serviceNames[2], "RPC"));
        // Core diagnostics use native Windows and .NET providers. PowerShell is
        // optional and is checked by the PowerShell Center when explicitly used.
        bool nvidia = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvapi64.dll"));
        items.Add(new("NVAPI", nvidia, nvidia ? "nvapi64.dll dostupná" : "NVIDIA/NVAPI není dostupná"));
        return new SelfDiagnosticReport(DateTime.UtcNow, items);
    }

    private static SelfDiagnosticItem CheckService(
        IReadOnlyDictionary<string, ServiceControllerStatus>? services, string name, string label)
    {
        if (services is null)
            return new SelfDiagnosticItem(label, false, "Stav nelze ověřit");
        if (!services.TryGetValue(name, out ServiceControllerStatus status))
            return new SelfDiagnosticItem(label, false, "Služba nenalezena");
        bool ok = status is ServiceControllerStatus.Running or ServiceControllerStatus.Paused;
        return new SelfDiagnosticItem(label, ok, status.ToString());
    }
}
