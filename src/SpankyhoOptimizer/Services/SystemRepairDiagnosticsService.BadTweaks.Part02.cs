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

}
