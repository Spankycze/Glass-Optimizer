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

    private static List<TweakDefinition> SystemTweaksPhase(System.Collections.Generic.List<TweakDefinition> list)
    {
        list.AddRange(new[]
        {
            TweakFactory.Dword("sys.longpaths", "system", "Windows", "Win32 dlouhé cesty", "Povolí moderním aplikacím používat cesty delší než 260 znaků.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\FileSystem", "LongPathsEnabled", 1, 0, false, true),
            TweakFactory.Dword("sys.noautorestartsignin", "system", "Přihlášení", "Nevynucovat automatické přihlášení po restartu", "Zakáže automatické použití přihlašovacích údajů po Windows Update restartu.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", "DisableAutomaticRestartSignOn", 1, 0, false, true),
            TweakFactory.Dword("sys.backgroundaccess", "system", "Background", "Omezit background aktivitu Store aplikací", "Volitelné globální omezení background aplikací; může omezit jejich notifikace.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("sys.verboseboot", "system", "Boot", "Podrobné stavové zprávy při startu", "Zobrazí detailnější informace během přihlášení a vypínání.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", "VerboseStatus", 1, 0, false, false, TweakRisk.Optional)
        });
        list.AddRange(new[]
        {
            TweakFactory.Dword("sys.wpbt", "system", "Boot / Firmware", "Blokovat WPBT execution", "Zakáže spuštění OEM programů injektovaných přes Windows Platform Binary Table.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Session Manager", "DisableWpbtExecution", 1, null, true, true, TweakRisk.Safe, true),
            TweakFactory.Command("sys.hibernation", "system", "Napájení", "Hibernace vypnutá", "Vypne hibernaci včetně hiberfil.sys přes powercfg. Na notebooku ponech jako volitelné.", async ct => { using var k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Power"); return Convert.ToInt32(k?.GetValue("HibernateEnabled") ?? 1) == 0; }, async (on, ct) => { var r = await ProcessRunner.RunAsync("powercfg.exe", on ? "/hibernate off" : "/hibernate on", TimeSpan.FromSeconds(30), ct).ConfigureAwait(false); if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut); }, false, TweakRisk.Optional, true),
            TweakFactory.Dword("sys.largesystemcache", "system", "Scheduler / paměť", "Large System Cache = Windows default", "Ponechá desktopový Windows default místo serverového cache režimu.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management", "LargeSystemCache", 0, 1, false, true),
            TweakFactory.Dword("sys.powerthrottle", "system", "Scheduler / napájení", "Vypnout Power Throttling", "Volitelně zabrání Windows omezovat výkon procesů na pozadí; vhodnější pro desktop než notebook.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Power\\PowerThrottling", "PowerThrottlingOff", 1, 0, false, false, TweakRisk.Optional, true, "Střední", "Může zvýšit spotřebu a teploty na notebooku."),
            TweakFactory.Dword("sys.autorebootcrash", "system", "Stabilita", "Automatický restart po BSOD vypnutý", "Po pádu nechá chybovou obrazovku viditelnou pro diagnostiku.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\CrashControl", "AutoReboot", 0, 1, false, false, TweakRisk.Optional),

            TweakFactory.Dword("sys.pca", "system", "Kompatibilita", "Program Compatibility Assistant vypnutý", "Advanced: vypne heuristickou kompatibilitu starších aplikací.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\AppCompat", "DisablePCA", 1, null, true, false, TweakRisk.Advanced, true, "Střední", "Může zhoršit spouštění starších programů a instalátorů."),
            TweakFactory.Dword("sys.inventory", "system", "Background", "Application Inventory vypnutý", "Omezí sběr inventáře kompatibility aplikací.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\AppCompat", "DisableInventory", 1, null, true, true),
            TweakFactory.Dword("sys.ait", "system", "Background", "Application Impact Telemetry vypnutá", "Omezí AppCompat telemetrii.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\AppCompat", "AITEnable", 0, null, true, true),
            TweakFactory.Dword("sys.devicecompanion", "system", "Zařízení", "Prevent Device Companion Apps", "Brání Windows stahovat doprovodný software jen kvůli připojenému zařízení.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\Device Metadata", "PreventDeviceMetadataFromNetwork", 1, null, true, true),
        });
        list.AddRange(GTweakPortCatalog.SystemTweaks());
        list.AddRange(WinhancePortCatalog.SystemTweaks());
        return list;
    }
}
