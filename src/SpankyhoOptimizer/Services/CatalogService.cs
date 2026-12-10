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
    [GeneratedRegex(@"^\s*hypervisorlaunchtype\s+Off\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BcdHypervisorOffRegex();
    public static readonly IReadOnlyList<SectionDefinition> Sections = new List<SectionDefinition>
    {
        new("overview", "Přehled", "Stav systému a rychlé profily", "\ue80f"),
        new("power", "Power Plan", "Výkonový plán a pokročilé napájení", "\ue945"),
        new("gpu", "GPU / Display", "Grafika, DWM a zobrazování", "\ue7f8"),
        new("network", "Internet / Síť", "TCP/IP, NIC a síťová latence", "\ue774"),
        new("storage", "Úložiště / NVMe", "SSD/NVMe, TRIM a údržba", "\ue7c3"),
        new("system", "Systémové tweaky", "Windows, boot a virtualizace", "\ue770"),
        new("usb", "USB / HID", "USB zařízení, napájení a čištění", "\uecf0"),
        new("lianli", "Ventilátory", "Lian Li SL-Infinity • RPM • teplota CPU • RGB bez L-Connect", "\ue9ca"),
        new("startup", "Po spuštění", "Programy spouštěné s Windows", "\ue7b8"),
        new("themes", "Personalizace", "Glass Windows, tapety, kurzory a PowerShell", "\ue771"),
        new("ui", "UI / Explorer", "Průzkumník, taskbar a vzhled Windows", "\ue771"),
        new("update", "Windows Update", "Aktualizace a Delivery Optimization", "\ue895"),
        new("spicetify", "Spotify / Spicetify", "Themes, extensions, Marketplace a správa Spotify klienta", "\ue93f"),
        new("privacy", "Soukromí", "Telemetry, oprávnění aplikací a doporučený obsah", "\ue72e"),
        new("ai", "AI Debloater", "Copilot, Recall a AI komponenty Windows", "\ue99a"),
        new("ai-runtime", "AI System Runtime", "Lokální AI řízení výkonu, ventilátorů a systémových prostředků", "\ue99a"),
        new("defender", "Defender", "Microsoft Defender na jednom místě", "\uea18"),
        new("debloat", "Debloater", "Volitelné Windows aplikace a komponenty", "\ue74d"),
        new("fixer", "Fixer", "SFC, DISM a opravy Windows", "\ue90f"),
        new("powershell", "PowerShell", "PowerShell 7 a Windows Terminal tweaker", "\ue756"),
        new("activity", "Aktivita", "Procesy a vytížení systému", "\ue9d9"),
        new("restore", "Záloha / Obnova", "Restore Point a návrat změn", "\ue777"),
        new("extensions", "Rozšíření / Nástroje", "Winget, pluginy, Optional Features a upstream zdroje", "\ue74c"),
        new("cursor", "Cursor", "Vlastní systémové kurzory a motivy", "\ue7c9"),
        new("settings", "Nastavení", "Vzhled a chování aplikace", "\ue713")
    };

    private static readonly Dictionary<string, SectionDefinition> SectionIndex = Sections.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, List<TweakDefinition>> TweakCache = new(StringComparer.OrdinalIgnoreCase);

    // Glass System Tweaks reuses these six definitions across System/UI/Privacy.
    // Keeping them independent from the full UI/Privacy factories avoids constructing ~70
    // unrelated definitions on the first System navigation.
    private static readonly TweakDefinition GlassUiTransparency =
        TweakFactory.Dword("ui.transparency", "ui", "Vzhled", "Vypnout průhlednost", "Méně vizuálních efektů.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "EnableTransparency", 0, 1, false, false, TweakRisk.Optional);
    private static readonly TweakDefinition GlassUiTaskAnimations =
        TweakFactory.Dword("ui.taskanim", "ui", "Vzhled", "Vypnout animace taskbaru", "Omezí animace shellu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "TaskbarAnimations", 0, 1, false, false, TweakRisk.Optional);
    private static readonly TweakDefinition GlassPrivacyTelemetry =
        TweakFactory.Dword("privacy.telemetry", "privacy", "Telemetry", "Omezit diagnostická data", "AllowTelemetry policy.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection", "AllowTelemetry", 0, null, deleteOnDisable: true, recommended: true, TweakRisk.Safe, restart: true);
    private static readonly TweakDefinition GlassPrivacyAdvertisingId =
        TweakFactory.Dword("privacy.adid", "privacy", "Privacy", "Advertising ID vypnuté", "Vypne personalizované reklamní ID.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo", "Enabled", 0, 1, deleteOnDisable: false, recommended: true);
    private static readonly TweakDefinition GlassPrivacyTailored =
        TweakFactory.Dword("privacy.tailored", "privacy", "Privacy", "Tailored Experiences vypnuté", "Vypne personalizaci z diagnostických dat.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1, deleteOnDisable: false, recommended: true);
    private static readonly TweakDefinition GlassPrivacyActivity =
        TweakFactory.Dword("privacy.activity", "privacy", "Privacy", "Activity History upload vypnutý", "Omezení cloud activity history.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\System", "UploadUserActivities", 0, null, deleteOnDisable: true, recommended: true);

    // The same registry switches appear in System and in their original UI/Privacy groups.
    private static TweakDefinition Glass26H2Tweak(string id, string group) => id switch
    {
        "ui.endtask" => TweakFactory.Dword("ui.endtask", "ui", group, "End Task v pravém kliku", "Přidá možnost ukončit aplikaci přímo z kontextové nabídky taskbaru.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\\TaskbarDeveloperSettings", "TaskbarEndTask", 1, null, true, false, TweakRisk.Optional, false, "Nízký", null, 22631, "Any", false),
        "ui.copydetails" => TweakFactory.Dword("ui.copydetails", "ui", group, "Detailní dialog kopírování", "File transfer dialog se standardně otevře v detailním režimu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\OperationStatusManager", "EnthusiastMode", 1, 0, false, false, TweakRisk.Optional, false, "Nízký", null, 22000, "Any", false),
        "ui.mergeconflicts" => TweakFactory.Dword("ui.mergeconflicts", "ui", group, "Zobrazovat konflikty slučování složek", "Explorer upozorní při slučování složek se stejným názvem.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "HideMergeConflicts", 0, 1, false, false, TweakRisk.Optional, false, "Nízký", null, 22000, "Any", false),
        "ui.persistfolders" => TweakFactory.Dword("ui.persistfolders", "ui", group, "Obnovit Explorer okna po přihlášení", "Znovu otevře předchozí okna Průzkumníka po přihlášení.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced", "PersistBrowsers", 1, 0, false, false, TweakRisk.Optional, false, "Nízký", null, 22000, "Any", false),
        "ui.mostused" => TweakFactory.Dword("ui.mostused", "ui", group, "Skrýt nejpoužívanější aplikace", "Skryje seznam nejpoužívanějších aplikací ve Start.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Start", "ShowFrequentList", 0, null, true, false, TweakRisk.Optional, false, "Nízký", null, 22000, "Any", false),
        "privacy.languageweb" => TweakFactory.Dword("privacy.languageweb", "privacy", group, "Weby bez přístupu k seznamu jazyků", "Omezí používání seznamu jazyků pro lokálně relevantní webový obsah.", RegistryHive.CurrentUser, "Control Panel\\International\\User Profile", "HttpAcceptLanguageOptOut", 1, null, true, true),
        "privacy.scoobe" => TweakFactory.Dword("privacy.scoobe", "privacy", group, "Vypnout Finish setting up Windows", "Zakáže SCOOBE návrhy na dokončení nastavení zařízení.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1, false, true),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null)
    };

    private static readonly TweakDefinition Glass26H2EndTask = Glass26H2Tweak("ui.endtask", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2CopyDetails = Glass26H2Tweak("ui.copydetails", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2MergeConflicts = Glass26H2Tweak("ui.mergeconflicts", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2PersistFolders = Glass26H2Tweak("ui.persistfolders", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2MostUsed = Glass26H2Tweak("ui.mostused", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2LanguageWeb = Glass26H2Tweak("privacy.languageweb", "Windows 26H2");
    private static readonly TweakDefinition Glass26H2Scoobe = Glass26H2Tweak("privacy.scoobe", "Windows 26H2");

    private static readonly IReadOnlyList<TweakDefinition> GlassSystemSupplementTweaks = new[]
    {
        GlassUiTaskAnimations, GlassUiTransparency, GlassPrivacyTelemetry,
        GlassPrivacyAdvertisingId, GlassPrivacyTailored, GlassPrivacyActivity,
        Glass26H2EndTask, Glass26H2CopyDetails, Glass26H2MergeConflicts,
        Glass26H2PersistFolders, Glass26H2MostUsed, Glass26H2LanguageWeb, Glass26H2Scoobe
    };

    public static IReadOnlyList<TweakDefinition> GetGlassSystemSupplementTweaks() => GlassSystemSupplementTweaks;

    public sealed record TweakCatalogSource(string Section, string? Sub, Func<List<TweakDefinition>> Factory);

    private static readonly TweakCatalogSource[] TweakSources =
    {
        new("system", null, SystemTweaks),
        new("gpu", null, GpuTweaks),
        new("memory", null, MemoryTweaks),
        new("storage", null, StorageTweaks),
        new("network", null, NetworkTweaks),
        new("components", "Služby", ServiceTweaks),
        new("components", "Ovladače", DriverTweaks),
        new("components", "Task Scheduler", TaskTweaks),
        new("ui", null, UiTweaks),
        new("update", null, UpdateTweaks),
        new("privacy", null, PrivacyTweaks),
        new("ai", null, AiTweaks),
        new("defender", null, GetDefenderTweaks)
    };

    private static readonly Dictionary<string, TweakCatalogSource> TweakSourceIndex =
        TweakSources.ToDictionary(
            x => x.Section + "|" + (x.Sub ?? string.Empty),
            StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<TweakCatalogSource> EnumerateTweakSources() => TweakSources;

    public static SectionDefinition GetSection(string key) =>
        SectionIndex.TryGetValue(key, out var section)
            ? section
            : throw new KeyNotFoundException("Unknown section: " + key);

    public static List<TweakDefinition> GetTweaks(string section, string? sub = null)
    {
        string effectiveSub = sub ?? string.Empty;
        if (section.Equals("components", StringComparison.OrdinalIgnoreCase) && effectiveSub.Length == 0)
            effectiveSub = "Služby";

        string cacheKey = section + "|" + effectiveSub;
        return TweakCache.GetOrAdd(cacheKey, key =>
        {
            if (!TweakSourceIndex.TryGetValue(key, out var source))
                return new List<TweakDefinition>();
            return source.Factory();
        });
    }


}
