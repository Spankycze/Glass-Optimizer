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
    private static TweakDefinition ExplorerFolderDiscoveryTweak()
    {
        const string path = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell";
        const string backupId = "ui.folderdiscovery";
        return TweakFactory.Command(
            backupId, "ui", "Explorer",
            "Vypnout automatické rozpoznávání typu složek",
            "Nastaví obecný typ složek bez mazání vlastních pohledů Exploreru.",
            ct =>
            {
                // TweakEngine runs DetectAsync on a thread-pool slot; the inner
                // Task.Run hop only added a second scheduler dispatch.
                ct.ThrowIfCancellationRequested();
                using var key = Registry.CurrentUser.OpenSubKey(path);
                return Task.FromResult(key?.GetValue("FolderType") is string value &&
                    string.Equals(value, "NotSpecified", StringComparison.OrdinalIgnoreCase));
            },
            async (on, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                if (on)
                {
                    // Old implementation irreversibly erased Bags and BagMRU.
                    // Preserve the original REG_SZ type and its absence instead.
                    await TweakFactory.Backups.SaveOriginalAsync(
                        backupId, RegistryHive.CurrentUser, path, "FolderType", ct)
                        .ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
                    key.SetValue("FolderType", "NotSpecified", RegistryValueKind.String);
                }
                else if (!await TweakFactory.Backups.RestoreAsync(backupId, ct)
                    .ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        "Chybí záloha původního typu složek; nebudu mazat nastavení Exploreru.");
                }
            },
            false, TweakRisk.Optional, true, "Nízký",
            "Původní individuální pohledy složek zůstávají zachované. Změna se může projevit až po novém otevření okna Exploreru.");
    }

    private static List<TweakDefinition> UpdateTweaks()
    {
        return new List<TweakDefinition>
        {
            TweakFactory.Dword("wu.drivers", "update", "Drivers", "Neinstalovat drivery přes Windows Update", "Volitelné pokud používáš vlastní GPU/NIC drivery.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1, null, true, false, TweakRisk.Advanced, true),
            TweakFactory.Dword("wu.delivery", "update", "Delivery Optimization", "Delivery Optimization P2P vypnuté", "Nepeeruje update data do internetu/LAN.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization", "DODownloadMode", 0, null, true, true),
            TweakFactory.Dword("wu.restarts", "update", "Restart", "No auto restart while users logged on", "Windows Update AU policy.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\AU", "NoAutoRebootWithLoggedOnUsers", 1, null, true, true),
            TweakFactory.Dword("wu.otherproducts", "update", "Microsoft Update", "Aktualizace dalších Microsoft produktů", "Zapne Microsoft Update pro Office a další podporované produkty.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings", "AllowMUUpdateService", 1, null, true, false, TweakRisk.Optional),
            TweakFactory.Dword("wu.restartnotify", "update", "Restart", "Zobrazovat restart notifikace", "Upozorní, když Windows Update vyžaduje restart.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings", "RestartNotificationsAllowed2", 1, 0, false, true),
            TweakFactory.Dword("wu.noexpeditedrestart", "update", "Restart", "Nerestartovat co nejdřív po update", "IsExpedited = 0; Windows nebude tlačit na co nejrychlejší restart po dokončení aktualizace.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings", "IsExpedited", 0, 1, false, true),
            TweakFactory.Dword("wu.latestfeatures", "update", "Feature Updates", "Nové funkce až standardním tempem", "Vypne opt-in na nejnovější funkce hned po vydání; bezpečnostní aktualizace zůstávají.", RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\WindowsUpdate\\UX\\Settings", "IsContinuousInnovationOptedIn", 0, 1, false, false, TweakRisk.Optional)
        }.Concat(GTweakPortCatalog.UpdateTweaks()).ToList();
    }

    private static List<TweakDefinition> PrivacyTweaks()
    {
        var list = PrivacyTweaksInitialPhase();
        PrivacyTweaksAddRange1Phase(list);
        PrivacyTweaksAddRange2Phase(list);
        PrivacyTweaksAddRange3Phase(list);
        return list.Where(x => !x.Id.StartsWith("sec.", StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static TweakDefinition SettingsSuggestedContentTweak()
    {
        const string path = "Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager";
        string[] names = { "SubscribedContent-338393Enabled", "SubscribedContent-353694Enabled", "SubscribedContent-353696Enabled" };
        return TweakFactory.Command("privacy.settingssuggestions", "privacy", "Doporučený obsah", "Doporučený obsah v Nastavení vypnutý", "Vypne všechny tři Suggested Content přepínače používané aplikací Nastavení.",
            ct =>
            {
                // TweakEngine runs DetectAsync on a thread-pool slot; the inner
                // Task.Run hop only added a second scheduler dispatch, and the
                // LINQ All() enumerator was a per-render allocation.
                ct.ThrowIfCancellationRequested();
                using var k = Registry.CurrentUser.OpenSubKey(path);
                if (k == null) return Task.FromResult(false);
                for (int i = 0; i < names.Length; i++)
                    if (Convert.ToInt32(k.GetValue(names[i]) ?? 1) != 0) return Task.FromResult(false);
                return Task.FromResult(true);
            },
            async (on, ct) =>
            {
                using var k = Registry.CurrentUser.CreateSubKey(path, true);
                foreach (var n in names) k.SetValue(n, on ? 0 : 1, RegistryValueKind.DWord);
            },
            true, TweakRisk.Safe, false, "Nízký", null);
    }

    private static List<TweakDefinition> AiTweaks()
    {
        return new List<TweakDefinition>
        {
            TweakFactory.Dword("ai.recall", "ai", "Recall", "Zakázat Recall snapshots", "WindowsAI policy zakáže ukládání Recall snímků.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI", "DisableAIDataAnalysis", 1, null, true, true, TweakRisk.Safe, true),
            TweakFactory.Dword("ai.recall2", "ai", "Recall", "Zakázat Recall", "Druhá policy používaná novějšími buildy Windows.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsAI", "DisableRecall", 1, null, true, true, TweakRisk.Safe, true),
            TweakFactory.Dword("ai.copilot", "ai", "Copilot", "Zakázat Windows Copilot", "Policy vypne systémový Copilot.", RegistryHive.CurrentUser, "Software\\Policies\\Microsoft\\Windows\\WindowsCopilot", "TurnOffWindowsCopilot", 1, null, true, false, TweakRisk.Optional, true),
            TweakFactory.Dword("ai.copilotbutton", "ai", "Copilot", "Skrýt tlačítko Copilot", "Skryje tlačítko v taskbaru.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "ShowCopilotButton", 0, 1, false, false, TweakRisk.Optional)
        }.Concat(GTweakPortCatalog.AiTweaks()).ToList();
    }

    public static List<TweakDefinition> GetDefenderTweaks()
    {
        int num = 12;
        List<TweakDefinition> list = new List<TweakDefinition>(num);
        CollectionsMarshal.SetCount(list, num);
        Span<TweakDefinition> span = CollectionsMarshal.AsSpan(list);
        span[0] = TweakFactory.Dword("def.rt", "defender", "Antivirus", "Real-time Protection vypnutá", "Advanced — Tamper Protection může změnu blokovat.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Real-Time Protection", "DisableRealtimeMonitoring", 1, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true, "Střední", "Snižuje ochranu proti malwaru.");
        span[1] = TweakFactory.Dword("def.beh", "defender", "Antivirus", "Behavior Monitoring vypnutý", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Real-Time Protection", "DisableBehaviorMonitoring", 1, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true, "Střední", "Snižuje ochranu proti malwaru.");
        span[2] = TweakFactory.Dword("def.ioav", "defender", "Antivirus", "IOAV / download scan vypnutý", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Real-Time Protection", "DisableIOAVProtection", 1, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true);
        span[3] = TweakFactory.Dword("def.script", "defender", "Antivirus", "Script scanning vypnutý", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Real-Time Protection", "DisableScriptScanning", 1, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true);
        span[4] = TweakFactory.Dword("def.cloud", "defender", "Cloud", "Cloud protection vypnutá", "SpynetReporting = 0.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Spynet", "SpynetReporting", 0, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true);
        span[5] = TweakFactory.Dword("def.samples", "defender", "Cloud", "Automatic sample submission vypnuté", "SubmitSamplesConsent = 2.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Spynet", "SubmitSamplesConsent", 2, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced);
        span[6] = TweakFactory.Dword("def.pua", "defender", "Exploit Guard", "PUA Protection vypnutá", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender", "PUAProtection", 0, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced);
        span[7] = TweakFactory.Dword("def.net", "defender", "Exploit Guard", "Network Protection vypnutá", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Windows Defender Exploit Guard\\Network Protection", "EnableNetworkProtection", 0, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced);
        span[8] = TweakFactory.Dword("def.cfa", "defender", "Exploit Guard", "Controlled Folder Access vypnutý", "Advanced.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender\\Windows Defender Exploit Guard\\Controlled Folder Access", "EnableControlledFolderAccess", 0, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced);
        span[9] = TweakFactory.Dword("def.disable", "defender", "Antivirus", "Defender Antivirus policy vypnutý", "Moderní Windows může politiku ignorovat při Tamper Protection.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows Defender", "DisableAntiSpyware", 1, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: true);
        span[10] = TweakFactory.Dword("def.smartscreen", "defender", "SmartScreen", "SmartScreen vypnutý", "Advanced — snižuje ochranu stažených souborů.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "EnableSmartScreen", 0, null, deleteOnDisable: true, recommended: false, TweakRisk.Advanced, restart: false, "Střední", "Snižuje reputační ochranu.");
        span[11] = TweakFactory.Command("def.firewall", "defender", "Firewall", "Defender Firewall vypnutý", "Samostatný přepínač; není součástí kompletního vypnutí Defender AV.", async (CancellationToken ct) => await Task.Run(FirewallStateService.AreAllActiveProfilesDisabledForUi, ct).ConfigureAwait(false), async delegate (bool on, CancellationToken ct)
        {
            bool enabled = !on;
            try
            {
                if (!RustNativeCore.TrySetFirewallAllProfiles(enabled, out _))
                {
                    ProcessResult processResult = await ProcessRunner.RunAsync("netsh.exe", "advfirewall set allprofiles state " + (enabled ? "on" : "off"), TimeSpan.FromSeconds(20L), ct).ConfigureAwait(false);
                    if (!processResult.Success)
                    {
                        throw new InvalidOperationException(processResult.StdErr);
                    }
                }
                if (!FirewallStateService.VerifyAllProfiles(enabled))
                    throw new InvalidOperationException("Windows Firewall nepotvrdil požadovaný stav všech profilů.");
            }
            finally
            {
                FirewallStateService.Invalidate();
            }
        }, recommended: false, TweakRisk.Advanced, restart: false, "Vysoký", "Vypnutí firewallu výrazně snižuje síťovou ochranu.");
        return list;
    }
}
