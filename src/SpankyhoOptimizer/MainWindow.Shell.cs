using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private StackPanel SideMenu = null!;
    private StackPanel CategoryBar = null!;
    private StackPanel HeroTextPanel = null!;
    private bool _heroDeferredCompleted;
    private Border HeaderCard = null!;
    private Border SubNavShell = null!;
    private Image? _heroBackgroundImage;
    private Border? _heroImageFrame;
    private bool _actionBarInitialized;
    private bool _mainTabsCompleted;
    private bool _heroActionButtonReady;
    private readonly Dictionary<string, Button> _categoryButtons = new();
    private string _activeCategory = "home";

    private static readonly (string Title, string Section)[] MainSectionItems =
    {
        ("Přehled","overview"),("Systémové tweaky","system"),("Power Plan","power"),
        ("Internet / Síť","network"),("GPU / Display","gpu"),("Úložiště / NVMe","storage"),
        ("USB / HID","usb"),("Ventilátory","lianli"),("Po spuštění","startup"),("UI / Explorer","ui"),("Personalizace","themes"),("Windows Update","update"),
        ("Spotify / Spicetify","spicetify"),("Soukromí","privacy"),("AI Debloater","ai"),("AI System Runtime","ai-runtime"),
        ("Defender","defender"),("Debloater","debloat"),("Fixer","fixer"),("Nastavení","settings")
    };

    private (string Title, string Section)[] GetAvailableMainSectionItems()
    {
        return IsLianLiSupported()
            ? MainSectionItems
            : MainSectionItems.Where(item => item.Section != "lianli").ToArray();
    }

    private bool _shellFirstPaintCompleted;
    private Border? _mainTabsShell;

    // Desktop acrylic is drawn behind XAML. Every full-window layer must
    // remain transparent, including the first frame and theme rebuilds.
    private Brush BuildShellBackdrop() => UseGlassChrome
        ? ThemeColor(0, 0, 0, 0)
        : SurfaceAltBrush();

    private void CompleteDeferredShellBackdrop()
    {
        if (_shellFirstPaintCompleted) return;
        _shellFirstPaintCompleted = true;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Brush backdrop = BuildShellBackdrop();

        RootGrid.Background = backdrop;
        if (_mainTabsShell != null) _mainTabsShell.Background = UseGlassChrome ? SidebarGlassBrush() : backdrop;
        _pageScroll.Background = backdrop;
        PageHost.Background = backdrop;
        UpdateGlassShell();

    }

    private void BuildShell()
    {
        var (shellPhase, shellBackdrop, rootCreateMs, rootColumnsMs, rootLayoutMs, heroMs, tabsMs, subNavMs) = BuildShellRootPhase();
        long hostMs = BuildShellScrollPhase(shellPhase, shellBackdrop);
        BuildShellChromePhase(shellPhase, rootCreateMs, rootColumnsMs, rootLayoutMs, heroMs, tabsMs, subNavMs, hostMs);
    }

    private const double StartupClientWidth = 1304d;
    private const double ShellTitleBarHeight = 44d;
    private static double ShellSidebarWidth => _darkTheme ? 200d : 188d;
    private static double HeroFrameLeft => ShellSidebarWidth + 1;
    private const double HeroFrameRight = 16d;
    private const double OverviewPageLift = 0d;

    private static double CalculateSectionHeroHeight(string? section, double clientWidth) =>
        string.Equals(section, "overview", StringComparison.OrdinalIgnoreCase)
            ? (_darkTheme ? 116d : 108d)
            : ShellTitleBarHeight;


    private const int DeferredSidebarBatchSize = 3;
    private const int DeferredSidebarBatchBudgetMs = 8;
    private int _deferredSidebarBatchCount;
    private long _deferredSidebarLongestBatchMs;
}
