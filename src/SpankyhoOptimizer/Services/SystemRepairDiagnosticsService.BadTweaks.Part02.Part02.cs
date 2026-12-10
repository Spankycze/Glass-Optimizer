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
    internal static async Task<WorkerAck> RepairBadTweaksLocalAsync(CancellationToken token = default)
    {
        // Explicit repair only: WMI's native binding Enable method replaces
        // the external PowerShell pipeline. Verify changes and roll back any
        // partially changed binding if the provider reports an error.
        await Task.Run(() => NativeNetworkBindingRepairService.EnableDisabled(token), token)
            .ConfigureAwait(false);

        foreach (string arg in new[] { "/deletevalue disabledynamictick", "/deletevalue useplatformclock" })
        {
            var bcd = await ProcessRunner.RunAsync("bcdedit.exe", arg, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            // The read-back is a read, and the setting it looks for is one the
            // core names, so it does not need a process of its own. The tool
            // stays behind it for a core that cannot answer, and its failure
            // still aborts: an unread store is not proof that anything was
            // removed.
            string? current = RustNativeCore.TryGetBcdCurrentRows();
            if (current is null)
            {
                var again = await ProcessRunner.RunAsync("bcdedit.exe", "/enum {current}", TimeSpan.FromSeconds(20), token)
                    .ConfigureAwait(false);
                if (!again.Success) throw new InvalidOperationException(again.StdErr + again.StdOut);
                current = again.StdOut;
            }
            string name = arg["/deletevalue ".Length..];
            bool stillPresent = RustNativeCore.TryReadBcdSettingLinePresent(
                current, name, out bool nativePresent)
                    ? nativePresent
                    : System.Text.RegularExpressions.Regex.IsMatch(current,
                        @"(?im)^\s*" + System.Text.RegularExpressions.Regex.Escape(name) + @"\s+",
                        System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(500));
            // The delete before this verdict is already committed to the BCD
            // store, so the state cache must not keep vouching for the old one
            // even when this or the next iteration aborts.
            BcdEditStateService.Invalidate();
            if (stillPresent)
                throw new InvalidOperationException("BCD read-back nepotvrdil odstranění " + name + ": " + bcd.StdErr + bcd.StdOut);
        }

        using (var boot = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Dfrg\BootOptimizeFunction", true))
            boot.SetValue("Enable", "Y", RegistryValueKind.String);

        // Fullscreen compatibility override is managed by the user's
        // approved Windows Default Guard group, with rollback journaling.
        using (var dwm = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\Dwm", true))
        {
            dwm.DeleteValue("OverlayTestMode", false);
            dwm.DeleteValue("EnableOverlay", false);
        }

        // TdrDelay is repaired by Windows Default Guard only when approved,
        // using its precise type check, write-ahead journal and readback.

        foreach (string thumbPath in new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache"
        })
        {
            using var thumb = Registry.LocalMachine.CreateSubKey(thumbPath, true);
            thumb.SetValue("Autorun", 0, RegistryValueKind.DWord);
        }

        // Native Service Control Manager avoids launching sc.exe for an idempotent repair.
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

        try
        {
            var memory = await MemoryStateService.ReadAsync(token).ConfigureAwait(false);
            using var control = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control", writable: false);
            int value = Convert.ToInt32(control?.GetValue("SvcHostSplitThresholdInKB") ?? 0);
            int ramKb = checked((int)Math.Round(memory.TotalRamGb * 1024d * 1024d));
            if (WindowsDefaultGuardService.IsLegacyRamSizedSvcHostOverride(value, ramKb))
                WindowsDefaultGuardService.RestoreLegacyRamSizedSvcHostOverride(value, token);
        }
        catch { }

        foreach (var (serviceName, targetStart) in new[]
        {
            ("DoSvc", "demand"),
            ("UsoSvc", "auto"),
            ("WaaSMedicSvc", "demand"),
            ("StorSvc", "demand"),
            ("ClipSVC", "demand"),
            ("InstallService", "demand"),
            ("PolicyAgent", "demand"),
            ("IKEEXT", "demand"),
            ("AppReadiness", "demand"),
            ("LanmanServer", "auto")
        })
        {
            if (ServiceSafetyService.ReadStartType(serviceName) != 4)
                continue;

            SetServiceStartModeNative(serviceName, targetStart == "auto" ? 2u : 3u, token);
        }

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
