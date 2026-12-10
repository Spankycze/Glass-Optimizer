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

    private static List<TweakDefinition> UiTweaksPhase(string adv)
    {
        var list = new List<TweakDefinition>
        {
            GlassUiTransparency,
            TweakFactory.Dword("ui.bluewindowaccent", "ui", "Vzhled", "Accent na titlebarech a okrajích", "Volitelné: použije systémový accent i na titlebar/window border. Není součástí Doporučených.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\DWM", "ColorPrevalence", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.inactiveblue", "ui", "Vzhled", "Tmavší modrý inactive accent", "WindowsModernizer hodnota pro neaktivní titlebar/border.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\DWM", "AccentColorInactive", unchecked((int)0xFF8A1A1E), null, true, true, TweakRisk.Optional),
            GlassUiTaskAnimations,
            TweakFactory.Dword("ui.snap", "ui", "Okna", "Snap Assist zapnutý", "Windows Snap Layouts.", RegistryHive.CurrentUser, adv, "EnableSnapAssistFlyout", 1, null, true, false),
            TweakFactory.Dword("ui.shake", "ui", "Okna", "Vypnout Aero Shake", "Zabrání minimalizaci ostatních oken zatřesením.", RegistryHive.CurrentUser, "Software\\Policies\\Microsoft\\Windows\\Explorer", "NoWindowMinimizingShortcuts", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.extensions", "ui", "Explorer", "Zobrazit přípony souborů", "Explorer ukáže skutečné přípony.", RegistryHive.CurrentUser, adv, "HideFileExt", 0, 1, false, true),
            TweakFactory.Dword("ui.hidden", "ui", "Explorer", "Zobrazit skryté soubory", "Chráněné systémové soubory zůstávají skryté.", RegistryHive.CurrentUser, adv, "Hidden", 1, 2, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.fullpath", "ui", "Explorer", "Plná cesta v titulku", "Ukáže celou cestu v okně Exploreru.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\CabinetState", "FullPath", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.compact", "ui", "Explorer", "Compact View", "Menší rozestupy mezi položkami.", RegistryHive.CurrentUser, adv, "UseCompactMode", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.launchthispc", "ui", "Explorer", "Otevírat Tento počítač", "Explorer místo Home otevře Tento počítač.", RegistryHive.CurrentUser, adv, "LaunchTo", 1, 2, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.navexpand", "ui", "Explorer", "Rozbalit navigaci do aktuální složky", "Levý strom sleduje aktuální umístění.", RegistryHive.CurrentUser, adv, "NavPaneExpandToCurrentFolder", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.navall", "ui", "Explorer", "Zobrazit všechny složky", "Rozšíří strom navigace Exploreru.", RegistryHive.CurrentUser, adv, "NavPaneShowAllFolders", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.separateprocess", "ui", "Explorer", "Explorer okna v odděleném procesu", "Lepší izolace při pádu okna Exploreru.", RegistryHive.CurrentUser, adv, "SeparateProcess", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.checkbox", "ui", "Explorer", "Checkboxy pro výběr souborů", "Zobrazí zaškrtávací políčka při výběru.", RegistryHive.CurrentUser, adv, "AutoCheckSelect", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.statusbar", "ui", "Explorer", "Stavový řádek Exploreru", "Zobrazí stavový řádek.", RegistryHive.CurrentUser, adv, "ShowStatusBar", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.driveletters", "ui", "Explorer", "Písmena disků před názvem", "Upřednostní písmeno jednotky před názvem.", RegistryHive.CurrentUser, adv, "ShowDriveLettersFirst", 4, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.emptydrives", "ui", "Explorer", "Zobrazit prázdné jednotky", "Neukrývá prázdné čtečky médií.", RegistryHive.CurrentUser, adv, "HideDrivesWithNoMedia", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.iconsnotthumbs", "ui", "Explorer", "Náhledy souborů zapnuté", "Povolí thumbnails místo pouze ikon.", RegistryHive.CurrentUser, adv, "IconsOnly", 0, 1, false, false),
            TweakFactory.Dword("ui.infotips", "ui", "Explorer", "InfoTips zapnuté", "Ponechá užitečné popisky souborů a složek.", RegistryHive.CurrentUser, adv, "ShowInfoTip", 1, 0, false, false),
            TweakFactory.Dword("ui.thumbcache", "ui", "Explorer výkon", "Thumbnail cache zapnutá", "Ponechá cache náhledů aktivní, aby Explorer zbytečně negeneroval thumbnails znovu.", RegistryHive.CurrentUser, adv, "DisableThumbnailCache", 0, 1, false, true),
            TweakFactory.Dword("ui.previewhandlers", "ui", "Explorer výkon", "Preview handlery zapnuté", "Povolí náhledové handlery v Exploreru.", RegistryHive.CurrentUser, adv, "ShowPreviewHandlers", 1, 0, false, true),
            TweakFactory.Dword("ui.nonetworkthumbsdb", "ui", "Explorer výkon", "Nevytvářet Thumbs.db na síti", "Na síťových složkách nevytváří lokální Thumbs.db metadata.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "DisableThumbsDBOnNetworkFolders", 1, 0, false, true),
            TweakFactory.Dword("ui.hoverfast", "ui", "UI Responsiveness", "Rychlejší taskbar hover", "ExtendedUIHoverTime = 100 ms.", RegistryHive.CurrentUser, adv, "ExtendedUIHoverTime", 100, null, true, true, TweakRisk.Safe),
            TweakFactory.Dword("ui.thumbhoverfast", "ui", "UI Responsiveness", "Rychlejší thumbnail preview", "ThumbnailLivePreviewHoverTime = 100 ms.", RegistryHive.CurrentUser, adv, "ThumbnailLivePreviewHoverTime", 100, null, true, true, TweakRisk.Safe),
            TweakFactory.Dword("ui.syncpromo", "ui", "Explorer", "Skrýt Explorer sync promo", "Skryje reklamní/sync provider bannery.", RegistryHive.CurrentUser, adv, "ShowSyncProviderNotifications", 0, 1, false, true),
            TweakFactory.Command("ui.shortcutarrow", "ui", "Plocha / Zástupci", "Odebrat šipku u zástupců", "Skryje overlay šipku pomocí vlastní transparentní ikony; neodstraňuje IsShortcut a nerozbíjí připnuté položky.", ct =>
            {
                // Pure in-memory read; the Task.Run hop only added a scheduler dispatch.
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(ShortcutAppearanceService.ShortcutArrowHidden());
            }, async (on, ct) => await ShortcutAppearanceService.SetShortcutArrowHiddenAsync(on, ct).ConfigureAwait(false), false, TweakRisk.Optional, false, "Nízký", null),
            TweakFactory.Command("ui.shortcutsuffix", "ui", "Plocha / Zástupci", "Nepsat „- Shortcut“ do názvu", "Nově vytvořené zástupce Windows nebude automaticky pojmenovávat s příponou „- Shortcut“.", ct =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(ShortcutAppearanceService.ShortcutSuffixDisabled());
            }, async (on, ct) => await ShortcutAppearanceService.SetShortcutSuffixDisabledAsync(on, ct).ConfigureAwait(false), false, TweakRisk.Optional, false, "Nízký", null),
            TweakFactory.Dword("ui.seconds", "ui", "Taskbar", "Sekundy v hodinách", "Zobrazí sekundy, pokud je build podporuje.", RegistryHive.CurrentUser, adv, "ShowSecondsInSystemClock", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.search", "ui", "Taskbar", "Skrýt hledání", "Start hledání zůstává dostupné.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Search", "SearchboxTaskbarMode", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.searchlocation", "ui", "Search", "Search bez polohy", "Windows Search nebude používat polohu uživatele.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Search", "AllowSearchToUseLocation", 0, 1, false, true),
            TweakFactory.Dword("ui.searchfeed", "ui", "Search", "Search feed vypnutý", "Vypne Microsoft Search feed v Search UI.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsMSFTSearchFeedEnabled", 0, 1, false, true),
            TweakFactory.Dword("ui.searchhistory", "ui", "Search", "Historie hledání zařízení vypnutá", "Neukládá device search history.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsDeviceSearchHistoryEnabled", 0, 1, false, true),
            TweakFactory.Dword("ui.searchmsa", "ui", "Search", "Microsoft Account cloud search vypnutý", "Omezí cloud výsledky z osobního Microsoft účtu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsMSACloudSearchEnabled", 0, 1, false, true),
            TweakFactory.Dword("ui.searchaad", "ui", "Search", "Work/School cloud search vypnutý", "Omezí cloud výsledky z AAD/work účtu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\SearchSettings", "IsAADCloudSearchEnabled", 0, 1, false, true),
            TweakFactory.Dword("ui.widgets", "ui", "Taskbar", "Skrýt Widgets", "Skryje tlačítko Widgety.", RegistryHive.CurrentUser, adv, "TaskbarDa", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.chat", "ui", "Taskbar", "Skrýt Chat / Teams", "Skryje tlačítko Chat/Teams.", RegistryHive.CurrentUser, adv, "TaskbarMn", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.taskview", "ui", "Taskbar", "Skrýt Task View", "Win+Tab zůstává funkční.", RegistryHive.CurrentUser, adv, "ShowTaskViewButton", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.desktopcorner", "ui", "Taskbar", "Vypnout roh Zobrazit plochu", "Vypne citlivý pravý roh taskbaru.", RegistryHive.CurrentUser, adv, "TaskbarSd", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.taskbarleft", "ui", "Taskbar", "Taskbar zarovnat vlevo", "Zarovná Start a připnuté ikony vlevo.", RegistryHive.CurrentUser, adv, "TaskbarAl", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.badges", "ui", "Taskbar", "Skrýt badge na taskbaru", "Skryje odznaky/počítadla na ikonách.", RegistryHive.CurrentUser, adv, "TaskbarBadges", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.smalltaskbar", "ui", "Taskbar", "Menší ikony taskbaru", "Windows 11 IconSizePreference = 0.", RegistryHive.CurrentUser, adv, "IconSizePreference", 0, null, true, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.desktoppeek", "ui", "Taskbar", "Vypnout Aero Peek náhled plochy", "Vypne náhled plochy při najetí na pravý okraj taskbaru.", RegistryHive.CurrentUser, adv, "DisablePreviewDesktop", 1, 0, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.recent", "ui", "Quick Access", "Skrýt nedávné soubory", "Quick Access nebude zobrazovat historii souborů.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "ShowRecent", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.frequent", "ui", "Quick Access", "Skrýt časté složky", "Quick Access nebude zobrazovat časté složky.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer", "ShowFrequent", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.trackapps", "ui", "Start", "Vypnout sledování aplikací", "Start nebude řadit programy podle používání.", RegistryHive.CurrentUser, adv, "Start_TrackProgs", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.trackdocs", "ui", "Start", "Vypnout sledování dokumentů", "Omezí historii naposledy otevřených dokumentů.", RegistryHive.CurrentUser, adv, "Start_TrackDocs", 0, 1, false, false, TweakRisk.Optional),
            TweakFactory.Dword("ui.startrecommend", "ui", "Start", "Omezit doporučení ve Start", "Vypne hlavní přepínač doporučeného obsahu na podporovaných buildech Windows 11.", RegistryHive.CurrentUser, adv, "Start_IrisRecommendations", 0, 1, false, true),
            TweakFactory.Dword("ui.startaccount", "ui", "Start", "Skrýt upozornění účtu ve Start", "Omezí account notification badges ve Start menu.", RegistryHive.CurrentUser, adv, "Start_AccountNotifications", 0, 1, false, true),
            Glass26H2Tweak("ui.endtask", "Taskbar"),
            Glass26H2Tweak("ui.copydetails", "Explorer"),
            Glass26H2Tweak("ui.mergeconflicts", "Explorer"),
            Glass26H2Tweak("ui.persistfolders", "Explorer"),
            Glass26H2Tweak("ui.mostused", "Start"),
            TweakFactory.Dword("ui.autoplay", "ui", "Explorer", "AutoPlay vypnutý", "Zakáže automatické nabídky po připojení médií a zařízení.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\AutoplayHandlers", "DisableAutoplay", 1, 0, false, false, TweakRisk.Optional, false, "Nízký", null, 22000, "Any", false),
            TweakFactory.Dword("ui.lockscreen", "ui", "Přihlášení", "Přeskočit Lock Screen", "Přejde rovnou na přihlašovací obrazovku.", RegistryHive.LocalMachine, "SOFTWARE\\Policies\\Microsoft\\Windows\\Personalization", "NoLockScreen", 1, null, true, false, TweakRisk.Optional, false),
            StringValueTweak("ui.stickyshift", "ui", "Input", "Vypnout Sticky Keys zkratku", "Zakáže aktivaci Sticky Keys pěti stisky Shift.", RegistryHive.CurrentUser, "Control Panel\\Accessibility\\StickyKeys", "Flags", "506", "510"),
            StringValueTweak("ui.numlock", "ui", "Input", "NumLock při startu", "Zapne NumLock pro přihlašovací obrazovku/default user.", RegistryHive.Users, ".DEFAULT\\Control Panel\\Keyboard", "InitialKeyboardIndicators", "2147483650", "2147483648"),
            StringValueTweak("ui.settingshome", "ui", "Settings", "Skrýt domovskou stránku Nastavení", "Skryje Home v aplikaci Nastavení bez odstranění ostatních stránek.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer", "SettingsPageVisibility", "hide:home", "show:home"),
            ExplorerFolderDiscoveryTweak(),
            TweakFactory.Dword("ui.bsoddetails", "ui", "Diagnostika", "Detailní BSOD parametry", "Zobrazí více technických informací při BSOD.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\CrashControl", "DisplayParameters", 1, 0, false, false, TweakRisk.Optional, true)
        };
        list.AddRange(GTweakPortCatalog.UiTweaks());
        list.AddRange(WinhancePortCatalog.UiTweaks());
        return list;
    }
}
