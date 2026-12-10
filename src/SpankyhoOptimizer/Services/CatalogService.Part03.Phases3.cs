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

    private static List<TweakDefinition> SystemTweaksPhase2()
    {
        var list = new List<TweakDefinition>
        {
            TweakFactory.Command("sys.audioenhancements", "system", "Zvuk", "Vypnout Audio Enhancements",
                "Volitelně vypne systémové a výrobní efekty na zvukových výstupech i mikrofonech. Před změnou ukládá původní hodnoty a při vypnutí přepínače je obnoví.",
                AudioEnhancementsTweakService.IsDisabledAsync,
                AudioEnhancementsTweakService.SetDisabledAsync,
                recommended: false, risk: TweakRisk.Optional, restart: false,
                impact: "Nízký", warning: "Může vypnout prostorový zvuk, korekce sluchátek a potlačení šumu mikrofonu. Obnova funguje pouze pro nastavení změněná Optimizerem.",
                requiresAdmin: true, lazyDetect: true),
            TweakFactory.Dword("sys.gamedvr", "system", "Gaming", "Vypnout Game DVR", "Zakáže nahrávání na pozadí.", RegistryHive.CurrentUser, "System\\GameConfigStore", "GameDVR_Enabled", 0, 1, false, true),
            TweakFactory.Dword("sys.capture", "system", "Gaming", "Vypnout App Capture", "Omezí background capture.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\GameDVR", "AppCaptureEnabled", 0, 1, false, true),
            TweakFactory.Dword("sys.gamebarquiet", "system", "Gaming", "Tichý Game Bar", "Nevynucuje Game Bar panel při startu.", RegistryHive.CurrentUser, "Software\\Microsoft\\GameBar", "ShowStartupPanel", 0, 1, false, true),
            TweakFactory.Dword("sys.faststartup", "system", "Boot", "Vypnout Fast Startup", "Volitelné pro čistší shutdown a boot.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power", "HiberbootEnabled", 0, 1, false, false, TweakRisk.Optional, true),
            TweakFactory.Dword("sys.silentapps", "system", "Background", "Tiché instalace návrhů vypnuté", "Zabrání Windows automaticky přidávat doporučené aplikace.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0, 1, false, true),
            TweakFactory.Dword("sys.restartapps", "system", "Background", "Restart aplikací po přihlášení vypnutý", "Windows znovu neotevře registrované aplikace po přihlášení.", RegistryHive.CurrentUser, "SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon", "RestartApps", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("sys.backgroundapps", "system", "Background", "UWP aplikace na pozadí zakázané", "Force Deny může omezit oznámení Store aplikací.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\AppPrivacy", "LetAppsRunInBackground", 2, null, true, false, TweakRisk.Advanced, true, "Střední", "Může omezit oznámení a synchronizaci aplikací."),
            TweakFactory.Dword("sys.vbs", "system", "Virtualizace", "VBS vypnuto", "Virtualization Based Security.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\DeviceGuard", "EnableVirtualizationBasedSecurity", 0, null, true, false, TweakRisk.Advanced, true, "Střední", "Snižuje ochranu systému."),
            TweakFactory.Dword("sys.hvci", "system", "Virtualizace", "HVCI / Memory Integrity vypnuto", "Hypervisor Enforced Code Integrity.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\DeviceGuard\\Scenarios\\HypervisorEnforcedCodeIntegrity", "Enabled", 0, null, true, false, TweakRisk.Advanced, true, "Střední", "Snižuje ochranu kernelu."),
            TweakFactory.Dword("sys.credguard", "system", "Virtualizace", "Credential Guard vypnutý", "Volitelná změna zabezpečení.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\Lsa", "LsaCfgFlags", 0, null, true, false, TweakRisk.Advanced, true, "Střední", "Snižuje ochranu přihlašovacích údajů."),
            FeatureOff("sys.hyperv", "system", "Virtualizace", "Hyper-V vypnuté", "Microsoft-Hyper-V-All", false),
            FeatureOff("sys.vmp", "system", "Virtualizace", "Virtual Machine Platform vypnutá", "VirtualMachinePlatform", false, "Vypnutí rozbije WSL2 a některé VM scénáře."),
            FeatureOff("sys.whp", "system", "Virtualizace", "Windows Hypervisor Platform vypnutá", "HypervisorPlatform", false, "Může rozbít emulátory/VM."),
            TweakFactory.Command("sys.hypervisor", "system", "Virtualizace", "Microsoft Hypervisor vypnutý", "bcdedit hypervisorlaunchtype Off.", async delegate(CancellationToken ct)
        {
            string output = await BcdEditStateService.GetCurrentForUiAsync(ct).ConfigureAwait(false);
            if (RustNativeCore.TryReadBcdHypervisorOff(output, out bool nativeOff)) return nativeOff;
            return BcdHypervisorOffRegex().IsMatch(output);
        }, async delegate(bool on, CancellationToken ct)
        {
            string arguments = (on ? "/set hypervisorlaunchtype off" : "/deletevalue hypervisorlaunchtype");
            ProcessResult processResult = await ProcessRunner.RunAsync("bcdedit.exe", arguments, TimeSpan.FromSeconds(20L), ct).ConfigureAwait(false);
            if (!processResult.Success)
            {
                throw new InvalidOperationException(processResult.StdErr);
            }
            BcdEditStateService.Invalidate();
        }, recommended: false, TweakRisk.Advanced, restart: true, "Střední", "Vypne virtualizační hypervisor.", lazyDetect: true)
        };
        return SystemTweaksPhase(list);
    }
}

