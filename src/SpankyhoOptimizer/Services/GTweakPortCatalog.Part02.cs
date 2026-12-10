using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    public static IEnumerable<TweakDefinition> UpdateTweaks()
    {
        yield break;
    }

    public static IEnumerable<TweakDefinition> ServiceTweaks()
    {
        string[] optional =
        {
            "WdiSystemHost", "WdiServiceHost", "TroubleshootingSvc",
            "DPS", "workfolderssvc", "dot3svc", "DevQueryBroker", "AppMgmt", "PushToInstall",
            "WwanSvc", "wlpasvc", "DusmSvc", "autotimesvc", "p2pimsvc",
            "WPDBusEnum", "WiaRpc", "BDESVC", "EFS", "LxpSvc", "WarpJITSvc", "AssignedAccessManagerSvc",
            "WFDSConMgrSvc", "CertPropSvc", "PerfHost", "pla", "wmiApSrv",
            "fhsvc", "wercplsupport", "diagsvc"
        };
        foreach (string service in optional)
            if (WindowsComponentCatalogPolicy.ServiceRegistered(service))
                yield return ServiceDisableTweak(service, ServiceLabel(service), TweakRisk.Optional);

        string[] advanced =
        {
            "vmicvmsession", "vmictimesync", "vmicshutdown", "vmicrdv", "vmickvpexchange",
            "vmicheartbeat", "vmicguestinterface", "HvHost", "vmicvss", "McpManagementService", "VacSvc",
            "spectrum", "SharedRealitySvc", "perceptionsimulation", "MixedRealityOpenXRSvc", "EntAppSvc",
            "embeddedmode", "wlidsvc", "WEPHOSTSVC",
            "DmEnrollmentSvc", "Netlogon", "DsSvc",
            "diagnosticshub.standardcollector.service"
        };
        foreach (string service in advanced)
            if (WindowsComponentCatalogPolicy.ServiceRegistered(service))
                yield return ServiceDisableTweak(service, ServiceLabel(service), TweakRisk.Advanced);
    }

    private static TweakDefinition StringTweak(string id, string section, string group, string name, string desc,
        RegistryHive hive, string path, string valueName, string enabledValue, string? disabledValue,
        bool recommended, TweakRisk risk, bool restart)
    {
        // The old disabledValue parameter is retained for existing callers.
        // OFF deliberately restores the exact original rather than applying
        // a synthetic default or deleting the user's previous value.
        _ = disabledValue;
        return TweakFactory.Command(id, section, group, name, desc,
            ct => Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(path, writable: false);
                object? actual = key?.GetValue(valueName, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames);
                return actual is string observed && key is not null &&
                    key.GetValueKind(valueName) == RegistryValueKind.String &&
                    string.Equals(observed, enabledValue, StringComparison.Ordinal);
            }, ct),
            (on, ct) => SetStringTweakAsync(on, id, hive, path, valueName, enabledValue, ct),
            recommended, risk, restart, "Nízký", null, 19041, "Any",
            hive == RegistryHive.LocalMachine, false,
            revert: ct => SetStringTweakAsync(false, id, hive, path, valueName, enabledValue, ct));
    }

    private static TweakDefinition PointerPrecisionOff()
    {
        const string path = "Control Panel\\Mouse";
        return TweakFactory.Command("gt.sys.pointerprecision", "system", "Input", "Enhance Pointer Precision vypnuté",
            "Vypne akceleraci myši a ponechá lineární odezvu kurzoru.",
            ct =>
            {
                ct.ThrowIfCancellationRequested();
                using RegistryKey? k = Registry.CurrentUser.OpenSubKey(path);
                bool disabled = k != null && PointerPrecisionNames.All(n => string.Equals(k.GetValue(n)?.ToString(), "0", StringComparison.Ordinal));
                return Task.FromResult(disabled);
            },
            SetPointerPrecisionAsync, false, TweakRisk.Optional, false, "Nízký",
            null, 19041, "Any", false, false,
            revert: token => SetPointerPrecisionAsync(false, token));
    }

    private static TweakDefinition RealtekAudioIdlePowerOff()
    {
        return TweakFactory.Command("gt.sys.realtekaudioidle", "system", "Audio",
            "Realtek audio power delay vypnutý", "Omezí uspávání Realtek HDA kodeku, které může způsobovat prodlevu/prasknutí při probuzení.",
            async ct => await Task.Run(() =>
            {
                string? path = FindRealtekPowerSettingsPath();
                if (path == null) return false;
                using RegistryKey? k = Registry.LocalMachine.OpenSubKey(path);
                return IsFfff(k?.GetValue("ConservationIdleTime") as byte[]) &&
                       IsFfff(k?.GetValue("PerformanceIdleTime") as byte[]) &&
                       IsZero(k?.GetValue("IdlePowerState") as byte[]);
            }, ct),
            SetRealtekAudioIdlePowerAsync, false, TweakRisk.Optional, true, "Nízký",
            "Použije se jen pokud je nalezen Realtek HDA driver.",
            19041, "Any", true, true,
            revert: token => SetRealtekAudioIdlePowerAsync(false, token));
    }

    private static string? FindRealtekPowerSettingsPath()
    {
        const string rootPath = "SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e96c-e325-11ce-bfc1-08002be10318}";
        using RegistryKey? root = Registry.LocalMachine.OpenSubKey(rootPath);
        if (root == null) return null;
        foreach (string sub in root.GetSubKeyNames())
        {
            if (sub.Equals("Properties", StringComparison.OrdinalIgnoreCase)) continue;
            using RegistryKey? k = root.OpenSubKey(sub);
            string desc = k?.GetValue("DriverDesc")?.ToString() ?? string.Empty;
            if (desc.Contains("Realtek", StringComparison.OrdinalIgnoreCase) &&
                k?.OpenSubKey("PowerSettings") is RegistryKey power)
            {
                power.Dispose();
                return rootPath + "\\" + sub + "\\PowerSettings";
            }
        }
        return null;
    }

    private static TweakDefinition ClassicContextMenu() =>
        TweakFactory.Command(ClassicMenuId, "ui", "Explorer",
            "Klasické kontextové menu Windows 10",
            "Na Windows 11 zobrazí plné klasické pravé menu bez mezikroku „Zobrazit další možnosti“.",
            DetectClassicMenuAsync,
            SetClassicMenuAsync, false, TweakRisk.Optional, true, "Nízký",
            "Odstraní pouze vlastní klíče; existující cizí nastavení zachovává.",
            22000, "Any", false, false,
            revert: token => SetClassicMenuAsync(false, token));

    private static TweakDefinition AdaptiveBrightnessOff()
    {
        const string path = "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers";
        return TweakFactory.Command("gt.ui.cabc", "ui", "Display", "Content Adaptive Brightness vypnutý",
            "Zakáže CABC/adaptive content brightness na podporovaných zařízeních.",
            async ct => await Task.Run(() =>
            {
                using RegistryKey? k = Registry.LocalMachine.OpenSubKey(path);
                return Convert.ToInt32(k?.GetValue("DisableCABC") ?? 0) == 1;
            }, ct), SetCabcAsync, false, TweakRisk.Optional, true, "Nízký", null, 22000, "Any", true, false,
            revert: token => SetCabcAsync(false, token));
    }

    private static TweakDefinition StartMenuLayoutTweak() =>
        TweakFactory.Command("gt.ui.startlayout", "ui", "Start",
            "Skrýt Recommended sekci ve Start",
            "Advanced kompatibilní Start layout: omezí Recommended sekci na podporovaných edicích Windows 11.",
            DetectStartLayoutAsync,
            SetStartLayoutAsync, false, TweakRisk.Optional, true, "Nízký",
            "Policy HideRecommendedSection nemusí být respektována ve Windows Home.",
            22000, "Any", true, false,
            revert: token => SetStartLayoutAsync(false, token));

    private static TweakDefinition MultiStringTweak(string id, string section, string group, string name, string desc,
        RegistryHive hive, string path, string[] names, string enabledValue, bool recommended, TweakRisk risk, bool restart)
    {
        return TweakFactory.Command(id, section, group, name, desc,
            ct => Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using RegistryKey root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(path, writable: false);
                if (key is null) return false;
                return names.All(valueName =>
                {
                    ct.ThrowIfCancellationRequested();
                    object? observed = key.GetValue(valueName, null,
                        RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return observed is string text &&
                           key.GetValueKind(valueName) == RegistryValueKind.String &&
                           string.Equals(text, enabledValue, StringComparison.Ordinal);
                });
            }, ct),
            (on, ct) => SetMultiStringsAsync(id, hive, path, names, enabledValue, on, ct),
            recommended, risk, restart, "Nízký", null, 19041, "Any",
            hive == RegistryHive.LocalMachine, false,
            revert: ct => SetMultiStringsAsync(id, hive, path, names, enabledValue, false, ct));
    }

    private static string ServiceLabel(string service) => service switch
    {
        "MMCSS" => "Multimedia Class Scheduler",
        "DPS" => "Diagnostic Policy Service",
        "WpnService" => "Windows Push Notifications",
        "WiaRpc" => "Windows Image Acquisition / Scanner",
        "BDESVC" => "BitLocker Drive Encryption",
        "EFS" => "Encrypting File System",
        "WPDBusEnum" => "Portable Device Enumerator",
        "WwanSvc" => "WWAN AutoConfig",
        _ => service
    };
}
