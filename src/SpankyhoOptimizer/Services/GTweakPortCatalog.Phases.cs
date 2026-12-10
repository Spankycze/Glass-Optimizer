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

    public static IEnumerable<TweakDefinition> UiTweaksPhase()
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
}

