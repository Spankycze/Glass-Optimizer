using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{
    private static RepairDiagnostic CheckServicePair(string area, string a, string b)
    {
        var statuses = RustNativeCore.TryGetServiceStatuses(new[] { a, b }) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        if (statuses is null || !statuses.TryGetValue(a, out ServiceControllerStatus statusA) ||
            !statuses.TryGetValue(b, out ServiceControllerStatus statusB))
            return new(area, "Unknown", false, "Stav služeb nelze ověřit přes NativeCore.");

        if (!RustNativeCore.TryQueryServiceStartType(a, out uint startA, out int errorA))
            return new(area, "Unknown", false, $"{a}: typ spuštění nelze ověřit (Win32 {errorA}).");
        if (!RustNativeCore.TryQueryServiceStartType(b, out uint startB, out int errorB))
            return new(area, "Unknown", false, $"{b}: typ spuštění nelze ověřit (Win32 {errorB}).");
        if (startA > (uint)ServiceStartMode.Disabled || startB > (uint)ServiceStartMode.Disabled)
            return new(area, "Unknown", false, "NativeCore vrátil neznámý typ spuštění služby.");

        bool ok = startA != (uint)ServiceStartMode.Disabled &&
                  startB != (uint)ServiceStartMode.Disabled;
        string actual = $"{a}: {statusA}/{(ServiceStartMode)startA} • " +
                        $"{b}: {statusB}/{(ServiceStartMode)startB}";
        return new(area, ok ? "Ready" : "Needs attention", ok, actual,
            "Obě služby nesmí být zakázané", actual);
    }

    private static RepairDiagnostic CheckStore()
    {
        try
        {
            var pm = new PackageManager();
            bool found = pm.FindPackagesForUser(string.Empty, "Microsoft.WindowsStore_8wekyb3d8bbwe").Any();
            string actual = found ? "Balíček Microsoft Store je přítomný" : "Balíček Microsoft Store chybí";
            return new("Microsoft Store", found ? "Installed" : "Missing", found,
                found ? "Windows Store package je přítomný." : "Windows Store package nebyl nalezen.",
                "Balíček Microsoft Store je nainstalovaný", actual);
        }
        catch (Exception ex) { return new("Microsoft Store", "Unknown", false, ex.Message); }
    }

    private static RepairDiagnostic CheckExplorer()
    {
        bool running = AiThirdPartyIdlePolicy.HasAnyRunningProcess("explorer");
        string actual = running ? "explorer.exe běží" : "explorer.exe neběží";
        return new("Explorer", running ? "Running" : "Stopped", running,
            running ? "explorer.exe běží." : "Explorer neběží.",
            "explorer.exe běží", actual);
    }

    private static async Task<RepairDiagnostic> CheckNetworkAsync(CancellationToken token)
    {
        // Health status still uses all eight samples and the same 25% loss
        // threshold; only its pacing is shorter than the 80ms jitter/latency
        // benchmark. Preserve distinct cache keys for different pacing.
        var sw = Stopwatch.StartNew();
        var r = await NetworkDiagnosticsService.MeasureAsync(
            samples: 8, token: token, intervalMs: 30).ConfigureAwait(false);
        LogService.Info("performance",
            $"REPAIR_NETWORK_PROBE ms={sw.ElapsedMilliseconds} samples={r.Sent} intervalMs=30");
        bool ok = r.Received > 0 && r.LossPercent < 25;
        string actual = r.Received > 0 ? $"{r.Target} • {r.AvgMs:0.0} ms • ztráta {r.LossPercent:0.0} %" : "Bez odpovědi";
        return new("Network", ok ? "Online" : "Needs attention", ok,
            r.Received > 0 ? $"{r.Target} • {r.AvgMs:0.0} ms • loss {r.LossPercent:0.0} %" : "Diagnostický cíl neodpověděl.",
            "Síť odpovídá a ztrátovost je pod 25 %", actual);
    }

    internal static IReadOnlyList<string> GetDisabledActiveNetworkBindings(CancellationToken token = default) =>
        NativeNetworkBindingRepairService.ReadDisabled(token);

    private static RepairDiagnostic CheckGameBar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR");
            object? value = key?.GetValue("AppCaptureEnabled");
            return new("Game Bar / Capture", "Detected", true, value == null ? "Windows default" : "AppCaptureEnabled=" + value);
        }
        catch (Exception ex) { return new("Game Bar / Capture", "Unknown", false, ex.Message); }
    }

    private static async Task<RepairDiagnostic> CheckNvidiaAsync(CancellationToken token)
    {
        try
        {
            var gpu = await GpuDriverService.DetectPrimaryGpuAsync(token);
            if (gpu == null) return new("GPU driver", "Not detected", false, "GPU nebyla detekována.");
            bool healthy = !string.IsNullOrWhiteSpace(gpu.DisplayVersion);
            return new("GPU driver", healthy ? "Installed" : "Needs attention", healthy, gpu.Name + " • " + gpu.DisplayVersion);
        }
        catch (Exception ex) { return new("GPU driver", "Unknown", false, ex.Message); }
    }
}
