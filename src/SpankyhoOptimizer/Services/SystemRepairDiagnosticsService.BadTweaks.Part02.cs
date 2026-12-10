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
    private static BadTweaksRegistry ReadBadTweaksRegistry() =>
        TryReadBadTweaksRegistryNative(out var snapshot) ? snapshot : ReadBadTweaksRegistryManaged();

    private static bool TryReadBadTweaksRegistryNative(out BadTweaksRegistry snapshot)
    {
        object?[]? boot = TryReadRegistryObjects(RegistryHive.LocalMachine, BootOptimizePath, "Enable");
        object?[]? game = TryReadRegistryObjects(RegistryHive.CurrentUser, GameConfigStorePath, "GameDVR_FSEBehaviorMode");
        object?[]? dwm = TryReadRegistryObjects(RegistryHive.LocalMachine, DwmPath, "OverlayTestMode", "EnableOverlay");
        object?[]? graphics = TryReadRegistryObjects(RegistryHive.LocalMachine, GraphicsDriversPath, "TdrDelay");
        object?[]? thumbnail = TryReadRegistryObjects(RegistryHive.LocalMachine, ThumbnailCachePath, "Autorun");
        object?[]? thumbnailWow = TryReadRegistryObjects(RegistryHive.LocalMachine, ThumbnailCacheWowPath, "Autorun");
        object?[]? memory = TryReadRegistryObjects(RegistryHive.LocalMachine, MemoryManagementPath, "DisablePagingExecutive");
        object?[]? multimedia = TryReadRegistryObjects(RegistryHive.LocalMachine, MultimediaProfilePath, "SystemResponsiveness");
        object?[]? desktop = TryReadRegistryObjects(RegistryHive.CurrentUser, DesktopPath, "AutoEndTasks", "HungAppTimeout", "WaitToKillAppTimeout");
        object?[]? control = TryReadRegistryObjects(RegistryHive.LocalMachine, ControlPath, "WaitToKillServiceTimeout", "SvcHostSplitThresholdInKB");
        object?[]? reserve = TryReadRegistryObjects(RegistryHive.LocalMachine, ReserveManagerPath, "ShippedWithReserves");
        object?[]? update = TryReadRegistryObjects(RegistryHive.LocalMachine, WindowsUpdateSettingsPath, "PauseUpdatesExpiryTime");
        object?[]? au = TryReadRegistryObjects(RegistryHive.LocalMachine, WindowsUpdateAuPath, "NoAutoUpdate");

        if (boot is null || game is null || dwm is null || graphics is null || thumbnail is null ||
            thumbnailWow is null || memory is null || multimedia is null || desktop is null ||
            control is null || reserve is null || update is null || au is null)
        {
            snapshot = null!;
            return false;
        }

        snapshot = new BadTweaksRegistry(
            boot[0], game[0], dwm[0], dwm[1], graphics[0], thumbnail[0], thumbnailWow[0],
            memory[0], multimedia[0], desktop[0], desktop[1], desktop[2], control[0], control[1],
            reserve[0], update[0], au[0]);
        return true;
    }

    private static object?[]? TryReadRegistryObjects(
        RegistryHive hive, string subkey, params string[] names)
    {
        RustNativeCore.RegistryValuesSnapshot? snapshot =
            RustNativeCore.TryReadRegistryValues(hive, RegistryView.Default, subkey, names);
        // GetValue expands REG_EXPAND_SZ; keep the managed fallback for that kind.
        if (snapshot is null || snapshot.Value.Values.Any(value => value.Kind == 2)) return null;
        return snapshot.Value.Values.Select(value => value.Value).ToArray();
    }

    private static BadTweaksRegistry ReadBadTweaksRegistryManaged()
    {
        using var boot = Registry.LocalMachine.OpenSubKey(BootOptimizePath);
        using var game = Registry.CurrentUser.OpenSubKey(GameConfigStorePath);
        using var dwm = Registry.LocalMachine.OpenSubKey(DwmPath);
        using var graphics = Registry.LocalMachine.OpenSubKey(GraphicsDriversPath);
        using var thumbnail = Registry.LocalMachine.OpenSubKey(ThumbnailCachePath);
        using var thumbnailWow = Registry.LocalMachine.OpenSubKey(ThumbnailCacheWowPath);
        using var memory = Registry.LocalMachine.OpenSubKey(MemoryManagementPath);
        using var multimedia = Registry.LocalMachine.OpenSubKey(MultimediaProfilePath);
        using var desktop = Registry.CurrentUser.OpenSubKey(DesktopPath);
        using var control = Registry.LocalMachine.OpenSubKey(ControlPath);
        using var reserve = Registry.LocalMachine.OpenSubKey(ReserveManagerPath);
        using var update = Registry.LocalMachine.OpenSubKey(WindowsUpdateSettingsPath);
        using var au = Registry.LocalMachine.OpenSubKey(WindowsUpdateAuPath);
        return new BadTweaksRegistry(
            boot?.GetValue("Enable"),
            game?.GetValue("GameDVR_FSEBehaviorMode"),
            dwm?.GetValue("OverlayTestMode"),
            dwm?.GetValue("EnableOverlay"),
            graphics?.GetValue("TdrDelay"),
            thumbnail?.GetValue("Autorun"),
            thumbnailWow?.GetValue("Autorun"),
            memory?.GetValue("DisablePagingExecutive"),
            multimedia?.GetValue("SystemResponsiveness"),
            desktop?.GetValue("AutoEndTasks"),
            desktop?.GetValue("HungAppTimeout"),
            desktop?.GetValue("WaitToKillAppTimeout"),
            control?.GetValue("WaitToKillServiceTimeout"),
            control?.GetValue("SvcHostSplitThresholdInKB"),
            reserve?.GetValue("ShippedWithReserves"),
            update?.GetValue("PauseUpdatesExpiryTime"),
            au?.GetValue("NoAutoUpdate"));
    }

    private static bool IsCriticalMaintenanceTask(TaskInfo task)
    {
        if (RustNativeCore.TryRepairIsCriticalMaintenanceTask(task.Path, out bool isCritical))
            return isCritical;
        return task.Path.Equals(@"\Microsoft\Windows\Defrag\ScheduledDefrag", StringComparison.OrdinalIgnoreCase) ||
               task.Path.StartsWith(@"\Microsoft\Windows\UpdateAssistant\", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task RepairBadTweaksAsync(CancellationToken token = default)
    {
        if (!WorkerExecutionContext.IsWorker)
        {
            // A lost worker answer does not undo repairs the worker already
            // applied; the scan cache must go either way.
            try
            {
                await WorkerClientService.RunAsync<WorkerAck>("repair-bad-tweaks", timeout: TimeSpan.FromMinutes(2), token: token).ConfigureAwait(false);
            }
            finally
            {
                InvalidateCache();
            }
            return;
        }
        await RepairBadTweaksLocalAsync(token).ConfigureAwait(false);
    }

    private static void SetServiceStartModeNative(string name, uint startMode, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (startMode is not (2u or 3u))
            throw new ArgumentOutOfRangeException(nameof(startMode), "Repair permits only Automatic or Manual.");
        if (!NativeCore.ChangeServiceStartType(name, startMode, out int error))
            throw new System.ComponentModel.Win32Exception(error, "Cannot restore service " + name);
        int? actual = ServiceSafetyService.ReadStartType(name);
        if (actual != startMode)
            throw new InvalidOperationException("Service start-mode read-back mismatch: " + name +
                " expected=" + startMode + " actual=" + (actual?.ToString() ?? "missing"));
    }

    internal static void VerifyNativeServiceRepairReadOnly()
    {
        // No write operations: validate the same registry/status providers as the
        // real repair action, on the existing MMCSS Windows service.
        var statuses = RustNativeCore.TryGetServiceStatuses(new[] { "MMCSS" }) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        if (statuses is null || !statuses.TryGetValue("MMCSS", out ServiceControllerStatus status))
            throw new InvalidOperationException("Native service status snapshot unavailable for MMCSS.");
        if (!RustNativeCore.TryQueryServiceStartType("MMCSS", out uint startType, out int error))
            throw new System.ComponentModel.Win32Exception(error, "Cannot query MMCSS service start type.");
        if (startType > (uint)ServiceStartMode.Disabled)
            throw new InvalidOperationException("Native service start type is invalid for MMCSS.");
        int? registryMode = ServiceSafetyService.ReadStartType("MMCSS");
        if (registryMode == null || registryMode != (int)startType)
            throw new InvalidOperationException("Native service state provider mismatch for MMCSS.");
        if (status is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped or
            ServiceControllerStatus.Paused or ServiceControllerStatus.StartPending or
            ServiceControllerStatus.StopPending or ServiceControllerStatus.ContinuePending or
            ServiceControllerStatus.PausePending))
            throw new InvalidOperationException("Native service status is invalid for MMCSS.");
    }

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
