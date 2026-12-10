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

    private static async Task RepairBadTweaksPhaseAAsync(CancellationToken token)
    {
        await RepairBadTweaksPhaseAAsyncPhase(token);
    }

    private static async Task RepairBadTweaksPhaseBAsync(CancellationToken token)
    {
        SetServiceStartModeNative("MMCSS", 2u, token);
        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var mmcss = new ServiceController("MMCSS");
            mmcss.Refresh();
            if (mmcss.Status == ServiceControllerStatus.Stopped) mmcss.Start();
            if (mmcss.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StartPending)
                mmcss.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            mmcss.Refresh();
            if (mmcss.Status != ServiceControllerStatus.Running)
                throw new InvalidOperationException("MMCSS se nepodařilo spustit: " + mmcss.Status);
        }, token).ConfigureAwait(false);

        // One approved source of truth for shared Windows-default registry
        // values. The guard journals BEFORE changes, verifies each readback
        // and respects disabled groups. Fixer does not bypass user consent.
        WindowsDefaultGuardService.RepairApprovedOnce(token);
        await WindowsActions.SetMemoryCompressionAsync(true, token).ConfigureAwait(false);

        await RepairBadTweaksPhaseBAsyncPhase(token);
    }

    private static async Task<WorkerAck> RepairBadTweaksPhaseCAsync(CancellationToken token)
    {
        foreach (string args in new[]
        {
            "int teredo set state default",
            "int ipv6 isatap set state default",
            "int ipv6 6to4 set state state=default",
            "int ipv6 set privacy state=enabled",
            "int ipv6 set global randomizeidentifier=enabled"
        })
        {
            var net = await ProcessRunner.RunAsync("netsh.exe", args, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            if (!net.Success) throw new InvalidOperationException(args + ": " + net.StdErr + net.StdOut);
        }
        NetworkTransitionStateService.Invalidate();

        using (var reserve = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", true))
            reserve.SetValue("ShippedWithReserves", 1, RegistryValueKind.DWord);

        using (var ux = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings", writable: true))
        {
            string? raw = ux?.GetValue("PauseUpdatesExpiryTime")?.ToString();
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset expiry) &&
                expiry.UtcDateTime > DateTime.UtcNow.AddYears(9))
            {
                foreach (string name in new[] { "PauseUpdatesStartTime", "PauseUpdatesExpiryTime", "PauseFeatureUpdatesStartTime", "PauseFeatureUpdatesEndTime", "PauseQualityUpdatesStartTime", "PauseQualityUpdatesEndTime" })
                    ux?.DeleteValue(name, false);
            }
        }
        using (var au = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", writable: true))
        {
            if ((RustNativeCore.TryCoerceDword(au?.GetValue("NoAutoUpdate")) ?? 0) == 1)
                au?.DeleteValue("NoAutoUpdate", false);
        }

        var scheduler = new TaskSchedulerService();
        var allTasks = await scheduler.GetBasicAsync(false, token).ConfigureAwait(false);
        var disabledCritical = allTasks.Where(IsCriticalMaintenanceTask).Where(x => !x.Enabled)
            .Select(x => (x.Path, true)).ToArray();
        if (disabledCritical.Length > 0)
        {
            var errors = await scheduler.SetEnabledBatchAsync(disabledCritical, token).ConfigureAwait(false);
            if (errors.Length > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Take(8)));
        }

        InvalidateCache();
        return new WorkerAck();
    }
}
