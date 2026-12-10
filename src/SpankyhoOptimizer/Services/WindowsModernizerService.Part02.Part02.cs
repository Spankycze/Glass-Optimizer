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


}
