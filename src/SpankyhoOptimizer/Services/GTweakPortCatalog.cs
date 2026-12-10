using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Functional equivalents of useful GTweak controls, adapted to the existing
/// Spankyho Optimizer catalog/UI. UI layout is intentionally untouched.
/// Source reference: Greedeks/GTweak (BSD-3-Clause).
/// </summary>
internal static partial class GTweakPortCatalog
{
    private const string ExplorerAdvanced = "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced";

    public static IEnumerable<TweakDefinition> SystemTweaks()
    {
        yield return PointerPrecisionOff();
        yield return StickyFilterShortcutsOff();
        yield return RealtekAudioIdlePowerOff();
        yield return PcHealthTweak();
        yield return LockScreenTimeoutTweak();
        yield return StoreAutoUpdateTweak();
        yield return ExeLaunchWarningsOff();
        foreach (var tweak in SystemInterfaceSystemTweaks()) yield return tweak;
    }

    public static IEnumerable<TweakDefinition> PrivacyTweaks()
    {
        yield return SettingSyncOff();
        yield return CeipTweak();
        yield return TweakFactory.Dword("gt.privacy.experiments", "privacy", "Telemetry",
            "Windows experimenty vypnuté", "Zakáže experimentační policy používanou pro A/B funkce Windows.",
            RegistryHive.LocalMachine, "SOFTWARE\\Microsoft\\PolicyManager\\current\\device\\System", "AllowExperimentation", 0, null,
            true, true, TweakRisk.Safe, true);
        yield return SpeechModelTweak();
        yield return UarTweak();
        yield return TweakFactory.Dword("gt.privacy.lockcamera", "privacy", "Activity / Usage",
            "Kamera na lock screenu vypnutá", "Zakáže kameru z uzamčené obrazovky.",
            RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\Personalization", "NoLockScreenCamera", 1, null,
            true, false, TweakRisk.Optional);
        yield return TweakFactory.Dword("gt.privacy.offlinemaps", "privacy", "Background",
            "Offline mapy bez auto-update", "Zakáže automatické stahování a aktualizaci offline map.",
            RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\Maps", "AutoDownloadAndUpdateMapData", 0, null,
            true, true, TweakRisk.Safe);
        yield return TweakFactory.Dword("gt.privacy.nvtelemetry", "privacy", "Vendor telemetry",
            "NVIDIA Telemetry Container vypnutý", "Vypne službu NvTelemetryContainer, pokud je nainstalovaná.",
            RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Services\\NvTelemetryContainer", "Start", 4, 2,
            false, false, TweakRisk.Optional, true, "Nízký", null, 19041, "nvidia");
        yield return TweakFactory.Dword("gt.privacy.inteltelemetry", "privacy", "Vendor telemetry",
            "Intel Telemetry service vypnutá", "Pokud existuje služba Telemetry od Intel komponenty, nastaví Disabled.",
            RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Services\\Telemetry", "Start", 4, 2,
            false, false, TweakRisk.Optional, true, "Nízký", null, 19041, "intel");
        yield return LocationProviderExtras();
        yield return CdpUserServiceOff();
        yield return HostsBlockTweak();
        foreach (var tweak in SystemInterfacePrivacyTweaks()) yield return tweak;
    }

    private static TweakDefinition CdpUserServiceOff() =>
        TweakFactory.Dword("gt.privacy.cdpusersvc", "privacy", "Background", "Connected Devices user service vypnutá",
            "Pouze pokročilé ruční nastavení: zakáže šablonu CDPUserSvc. Uživatelská instance se vytváří při přihlášení, takže pouhá změna zpět nemusí ihned obnovit její chod.",
            RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Services\\CDPUserSvc", "Start", 4, 2,
            false, false, TweakRisk.Advanced, true, "Vysoké",
            "NEVYPÍNAT při řešení pádů ctfmon.exe: mohou selhat související systémové služby zadávání a propojení zařízení. Obnovení může vyžadovat nové přihlášení.");

    public static IEnumerable<TweakDefinition> UiTweaks()
    {
        yield return StringTweak("gt.ui.menudelay", "ui", "Odezva shellu", "Rychlejší context menu",
            "MenuShowDelay = 20 ms místo Windows defaultu 400 ms.", RegistryHive.CurrentUser,
            "Control Panel\\Desktop", "MenuShowDelay", "20", "400", false, TweakRisk.Optional, true);
        yield return StringTweak("gt.ui.taskbarpreview", "ui", "Odezva shellu", "Rychlejší taskbar preview",
            "MouseHoverTime = 20 ms pro rychlejší náhledy taskbaru.", RegistryHive.CurrentUser,
            "Control Panel\\Mouse", "MouseHoverTime", "20", "400", false, TweakRisk.Optional, true);
        yield return StringTweak("gt.ui.cursorblink", "ui", "Odezva shellu", "Rychlejší blikání kurzoru",
            "CursorBlinkRate = 200 ms.", RegistryHive.CurrentUser, "Control Panel\\Desktop", "CursorBlinkRate",
            "200", "530", false, TweakRisk.Optional, false);
        yield return ThemeModeTweak("gt.ui.darkapps", "Tmavý režim aplikací",
            "Přepne systémové AppsUseLightTheme na tmavý režim.", "AppsUseLightTheme");
        yield return ThemeModeTweak("gt.ui.darksystem", "Tmavý režim systému",
            "Přepne taskbar/Start/system shell na tmavý režim.", "SystemUsesLightTheme");
        yield return TweakFactory.Dword("gt.ui.systemfiles", "ui", "Explorer", "Zobrazit chráněné systémové soubory",
            "Explorer zobrazí i protected operating system files. Používej jen při diagnostice.", RegistryHive.CurrentUser,
            ExplorerAdvanced, "ShowSuperHidden", 1, 0, false, false, TweakRisk.Advanced, false, "Střední",
            "Může zpřístupnit kritické systémové soubory běžnému uživateli.", 22000, "Any", false);
        yield return ClassicContextMenu();
        yield return WallpaperQualityTweak();
        yield return AdaptiveBrightnessOff();
        yield return DesktopIconTweak("gt.ui.iconpc", "Tento počítač", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}");
        yield return DesktopIconTweak("gt.ui.iconnetwork", "Síť", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}");
        yield return DesktopIconTweak("gt.ui.iconrecycle", "Koš", "{645FF040-5081-101B-9F08-00AA002F954E}");
        yield return DesktopIconTweak("gt.ui.iconcontrol", "Ovládací panely", "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}");
        yield return DesktopIconTweak("gt.ui.iconuser", "Uživatelské soubory", "{59031A47-3F72-44A7-89C5-5595FE6B30EE}");
        yield return DesktopIconTweak("gt.ui.icononedrive", "OneDrive", "{018D5C66-4533-4307-9B53-224DE2ED1FE6}");
        yield return ThisPcFolderTweak("gt.ui.folder3d", "3D Objects", "{0DB7E03F-FC29-4DC6-9020-FF41B59E513A}");
        yield return ThisPcFolderTweak("gt.ui.folderdesktop", "Plocha", "{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}");
        yield return ThisPcFolderTweak("gt.ui.folderdownloads", "Stažené soubory", "{088e3905-0323-4b02-9826-5d99428e115f}");
        yield return ThisPcFolderTweak("gt.ui.folderdocuments", "Dokumenty", "{d3162b92-9365-467a-956b-92703aca08af}");
        yield return ThisPcFolderTweak("gt.ui.folderpictures", "Obrázky", "{24ad3ad4-a569-4530-98e1-ab02f9417aa8}");
        yield return ThisPcFolderTweak("gt.ui.foldermusic", "Hudba", "{3dfdf296-dbec-4fb4-81d1-6a3438bcf4de}");
        yield return ThisPcFolderTweak("gt.ui.foldervideos", "Videa", "{f86fa3ab-70d2-4fc7-9c99-fcbf05467f3a}");
        yield return ExplorerGalleryTweak();
        yield return ExplorerOneDriveNavTweak();
        yield return ExplorerHomeTweak();
        yield return WindowMetricsPreset();
        yield return ScrollbarMetricsPreset();
        yield return StartMenuLayoutTweak();
        foreach (var tweak in SystemInterfaceUiTweaks()) yield return tweak;
    }

    public static IEnumerable<TweakDefinition> NetworkTweaks()
    {
        yield break;
    }


    private static bool IsFfff(byte[]? value) => value is { Length: > 0 } && value.All(b => b == 255);
    private static bool IsZero(byte[]? value) => value is { Length: > 0 } && value.All(b => b == 0);
    private static TweakDefinition SettingSyncOff() =>
        TweakFactory.Command(SettingSyncTweakId, "privacy", "Cloud / Sync",
            "Synchronizace Windows nastavení vypnutá",
            "Zakáže synchronizaci vybraných skupin Windows nastavení mezi zařízeními.",
            async ct => await Task.Run(() => SettingSyncGroups.All(group =>
            {
                ct.ThrowIfCancellationRequested();
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    SettingSyncRoot + "\\" + group);
                object? value = key?.GetValue("Enabled");
                return value is not null &&
                    key!.GetValueKind("Enabled") == RegistryValueKind.DWord &&
                    Convert.ToInt64(value) == 0;
            }), ct),
            SetSettingSyncAsync, false, TweakRisk.Optional, false, "Nízký",
            "Vypne synchronizaci některých osobních nastavení.",
            19041, "Any", false, false,
            revert: token => SetSettingSyncAsync(false, token));
    private static TweakDefinition LocationProviderExtras() =>
        TweakFactory.Command(LocationExtrasId, "privacy", "Location",
            "Location provider a scripting vypnuté",
            "Doplní globální Location tweak o starší Location Provider a scripting policies.",
            ct => Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(LocationExtrasPath, writable: false);
                if (key is null) return false;
                return LocationExtrasNames.All(name =>
                {
                    ct.ThrowIfCancellationRequested();
                    object? value = key.GetValue(name);
                    return value is not null &&
                           key.GetValueKind(name) == RegistryValueKind.DWord &&
                           Convert.ToInt64(value) == 1;
                });
            }, ct),
            SetLocationExtrasAsync, false, TweakRisk.Optional, true, "Nízký",
            "Může ovlivnit mapy, počasí a automatické časové pásmo.",
            19041, "Any", true, false,
            revert: token => SetLocationExtrasAsync(false, token));
    private static TweakDefinition ScrollbarMetricsPreset() =>
        MultiStringTweak("gt.ui.scrollbarsize", "ui", "Vzhled Windows", "Kompaktnější scrollbar",
            "Advanced WindowMetrics preset ScrollHeight/ScrollWidth = -210.", RegistryHive.CurrentUser,
            "Control Panel\\Desktop\\WindowMetrics", new[] { "ScrollHeight", "ScrollWidth" }, "-210", false, TweakRisk.Optional, true);

    private static TweakDefinition WindowMetricsPreset() =>
        MultiStringTweak("gt.ui.windowmetrics", "ui", "Vzhled Windows", "Kompaktnější titulkové tlačítko",
            "Advanced WindowMetrics preset CaptionHeight/CaptionWidth = -270.", RegistryHive.CurrentUser,
            "Control Panel\\Desktop\\WindowMetrics", new[] { "CaptionHeight", "CaptionWidth" }, "-270", false, TweakRisk.Optional, true);
}
