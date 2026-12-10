using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class CatalogService
{
    private static TweakDefinition DriverStartTweak(string service, string label, string reason, bool recommended, TweakRisk risk)
    {
        string path = "SYSTEM\\CurrentControlSet\\Services\\" + service;
        string id = "drv." + service;
        return new TweakDefinition
        {
            Id = id,
            Section = "components",
            Group = "Ovladače",
            Name = label,
            Description = reason,
            Recommended = recommended,
            Risk = risk,
            RestartRequired = true,
            Impact = "Nízký",
            HardwareScope = DriverHardwareScope(service),
            TechnicalTarget = $"Registry: HKLM\\{path}\\Start -> 4",
            RequiresAdmin = true,
            RegistryHive = RegistryHive.LocalMachine,
            RegistryPath = path,
            RegistryValueName = "Start",
            RegistryEnabledValue = 4,
            RevertMode = "OriginalRegistryValue",
            RevertAsync = async ct =>
            {
                if (!await TweakFactory.Backups.RestoreAsync(id, ct).ConfigureAwait(false))
                    throw new InvalidOperationException("Pro tento driver tweak není uložená původní hodnota.");
            },
            DetectAsync = ct =>
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, false);
                return Task.FromResult(key != null && Convert.ToInt32(key.GetValue("Start", -1)) == 4);
            },
SetAsync = async (on, ct) =>
            {
                if (on) await TweakFactory.Backups.SaveOriginalAsync(id, RegistryHive.LocalMachine, path, "Start", ct).ConfigureAwait(false);
                if (!on && await TweakFactory.Backups.RestoreAsync(id, ct).ConfigureAwait(false)) return;
                ct.ThrowIfCancellationRequested();
                // TweakEngine already executes this on a thread-pool slot, so the
                // extra Task.Run hop only added a second scheduler dispatch per
                // driver toggle (one per page render across ~20 drivers).
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, true) ?? throw new PlatformNotSupportedException($"Driver service {service} v tomto systemu není přítomný.");
                int original = Convert.ToInt32(key.GetValue("Start", 3));
                int desired = on ? 4 : 3;
                key.SetValue("Start", desired, RegistryValueKind.DWord);
if (Convert.ToInt32(key.GetValue("Start", -1)) != desired)
                {
                    key.SetValue("Start", original, RegistryValueKind.DWord);
                    throw new InvalidOperationException($"Read-back driveru {service} nepotvrdil Start={desired}; původní hodnota byla obnovena.");
                }
            }
        };
    }

    private static string DriverHardwareScope(string service) => service.ToLowerInvariant() switch
    {
        "flpydisk" or "sfloppy" => "Floppy",
        "serial" or "serenum" => "Serial",
        "bthusb" or "bthenum" or "bthleenum" or "bthhfenum" or "bthpan" or "rfcomm" or "hidbth" or "btha2dp" => "Bluetooth",
        "cdrom" => "Optical",
        _ => "Any"
    };

    private static List<TweakDefinition> TaskTweaks()
    {
        var list = new (string, string, string, bool)[]
        {
            ("\\Microsoft\\Windows\\Customer Experience Improvement Program\\Consolidator", "CEIP Consolidator", "Telemetry", true),
            ("\\Microsoft\\Windows\\Customer Experience Improvement Program\\UsbCeip", "USB CEIP", "Telemetry", true),
            ("\\Microsoft\\Windows\\Feedback\\Siuf\\DmClient", "Feedback DmClient", "Feedback", true),
            ("\\Microsoft\\Windows\\Feedback\\Siuf\\DmClientOnScenarioDownload", "Feedback scenario download", "Feedback", true),
            ("\\Microsoft\\Windows\\Maps\\MapsUpdateTask", "Maps Update", "Maps", true),
            ("\\Microsoft\\Windows\\Maps\\MapsToastTask", "Maps Toast", "Maps", true),
            ("\\Microsoft\\Windows\\Customer Experience Improvement Program\\KernelCeipTask", "Kernel CEIP", "Telemetry", true),
            ("\\Microsoft\\Windows\\Customer Experience Improvement Program\\BthSQM", "Bluetooth SQM", "Telemetry", true),
            ("\\Microsoft\\Windows\\Application Experience\\Microsoft Compatibility Appraiser", "Compatibility Appraiser", "Compatibility", false),
            ("\\Microsoft\\Windows\\Application Experience\\ProgramDataUpdater", "Program Data Updater", "Compatibility", false),
            ("\\Microsoft\\Windows\\Application Experience\\StartupAppTask", "Startup App Task", "Compatibility", false),
            ("\\Microsoft\\Windows\\Application Experience\\MareBackup", "Mare Backup", "Compatibility", false),
            ("\\Microsoft\\Windows\\Application Experience\\PcaPatchDbTask", "PCA Patch DB", "Compatibility", false),
            ("\\Microsoft\\Windows\\Application Experience\\SdbinstMergeDbTask", "SDB Merge DB", "Compatibility", false),
            ("\\Microsoft\\Windows\\DiskDiagnostic\\Microsoft-Windows-DiskDiagnosticDataCollector", "Disk Diagnostic Collector", "Diagnostics", false),
            ("\\Microsoft\\Windows\\DiskDiagnostic\\Microsoft-Windows-DiskDiagnosticResolver", "Disk Diagnostic Resolver", "Diagnostics", false),
            ("\\Microsoft\\Windows\\DiskFootprint\\Diagnostics", "Disk Footprint", "Diagnostics", false),
            ("\\Microsoft\\Windows\\Power Efficiency Diagnostics\\AnalyzeAll", "Power Efficiency Analyze", "Diagnostics", false),
            ("\\Microsoft\\Windows\\NetTrace\\GatherNetworkInfo", "Gather Network Info", "Diagnostics", false),
            ("\\Microsoft\\Windows\\Windows Error Reporting\\QueueReporting", "WER Queue Reporting", "Diagnostics", false),
            ("\\Microsoft\\Windows\\Autochk\\Proxy", "Autochk Proxy", "Telemetry", false),
            ("\\Microsoft\\Windows\\Location\\Notifications", "Location Notifications", "Location", false),
            ("\\Microsoft\\Windows\\Location\\WindowsActionDialog", "Location Action Dialog", "Location", false),
            ("\\Microsoft\\Windows\\Shell\\FamilySafetyMonitor", "Family Safety Monitor", "Family", false),
            ("\\Microsoft\\Windows\\Shell\\FamilySafetyRefreshTask", "Family Safety Refresh", "Family", false),
            ("\\Microsoft\\Windows\\SettingSync\\BackgroundUploadTask", "Settings Sync Upload", "Sync", false),
            ("\\Microsoft\\Windows\\SettingSync\\NetworkStateChangeTask", "Settings Sync Network", "Sync", false),
            ("\\Microsoft\\Windows\\Application Experience\\AitAgent", "Application Impact Telemetry", "Compatibility", false),
            ("\\Microsoft\\Windows\\PI\\Sqm-Tasks", "SQM Tasks", "Telemetry", false),
            ("\\Microsoft\\Windows\\CloudExperienceHost\\CreateObjectTask", "Cloud Experience Host", "Diagnostics", false),
            ("\\Microsoft\\Windows\\Shell\\FamilySafetyUpload", "Family Safety Upload", "Family", false),
            ("\\Microsoft\\Office\\OfficeTelemetryAgentFallBack2016", "Office Telemetry Fallback", "Office", false),
            ("\\Microsoft\\Office\\OfficeTelemetryAgentLogOn2016", "Office Telemetry Logon", "Office", false),
            ("\\StartAllBack Update", "StartAllBack Update", "Vendor / Updaters", false)
        }.Where(x => WindowsComponentCatalogPolicy.TaskRegistered(x.Item1))
         .Select(((string, string, string, bool) x) => TaskDisabledTweak(x.Item1, x.Item2, x.Item3, x.Item4)).ToList();
        list.AddRange(GTweakTaskCatalog.TaskTweaks());
        return list;
    }

    private static TweakDefinition TaskDisabledTweak(string full, string label, string group, bool recommended)
    {
        return TweakFactory.Command("task." + label.Replace(" ", ""), "components", group, label, "Naplánovaná úloha Windows.",
            async ct => !await new TaskSchedulerService().GetEnabledAsync(full, ct),
            async (on, ct) => await new TaskSchedulerService().SetEnabledAsync(full, !on, ct), recommended);
    }

    private static TweakDefinition StringValueTweak(string id, string section, string group, string name, string description, RegistryHive hive, string path, string valueName, string enabled, string disabled, bool recommended = false, TweakRisk risk = TweakRisk.Optional, bool restart = false)
    {
        return TweakFactory.Command(id, section, group, name, description, ct =>
        {
            // TweakEngine already runs DetectAsync on a thread-pool slot;
            // the inner Task.Run added a second scheduler hop per string tweak.
            using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = b.OpenSubKey(path);
            return Task.FromResult(string.Equals(Convert.ToString(k?.GetValue(valueName)), enabled, StringComparison.OrdinalIgnoreCase));
        }, async (on, ct) =>
        {
            using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = b.CreateSubKey(path, true);
            k.SetValue(valueName, on ? enabled : disabled, RegistryValueKind.String);
        }, recommended, risk, restart);
    }

    private static List<TweakDefinition> UiTweaks()
    {
        const string adv = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";
        return UiTweaksPhase(adv);
    }


}