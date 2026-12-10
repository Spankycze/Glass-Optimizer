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

    private (System.Diagnostics.Stopwatch ShellPhase, Brush ShellBackdrop, long RootCreateMs, long RootColumnsMs, long RootLayoutMs, long HeroMs, long TabsMs, long SubNavMs) BuildShellRootPhase()
    {
        _actionBarInitialized = false;
        _mainTabsCompleted = false;
        _deferredSidebarBatchCount = 0;
        _deferredSidebarLongestBatchMs = 0;
        _heroActionButtonReady = false;
        _categoryButtons.Clear();
        _activeCategory = string.Empty;
        var shellPhase = System.Diagnostics.Stopwatch.StartNew();
        long backdropStartMs = shellPhase.ElapsedMilliseconds;
        SystemBackdrop = UseDarkAcrylicBackdrop ? new OptimizerGlassBackdrop() : null;
        var shellBackdrop = BuildShellBackdrop();
        long backdropMs = shellPhase.ElapsedMilliseconds - backdropStartMs;
        RootGrid = new Grid { Background = shellBackdrop, RequestedTheme = _darkTheme ? ElementTheme.Dark : ElementTheme.Light };
        long rootCreateMs = shellPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"SHELL_ROOT_PHASE backdropMs={backdropMs} gridMs={rootCreateMs-backdropMs} totalMs={rootCreateMs}");
        // Startup shell is intentionally rowless: first RowDefinition activation costs
        // ~20 ms on this machine. Geometry is maintained with stretch + margins instead.
        long rootColumnsMs = shellPhase.ElapsedMilliseconds;
        long rootLayoutMs = shellPhase.ElapsedMilliseconds;

        HeaderCard = BuildHeroPlaceholder(shellBackdrop);
        Grid.SetColumnSpan(HeaderCard, 2);
        RootGrid.Children.Add(HeaderCard);
        long heroMs = shellPhase.ElapsedMilliseconds;

        var mainTabs = BuildMainTabs(shellBackdrop);
        // The complete sidebar is attached atomically after the
        // initial shell paint by ScheduleDeferredSidebarAfterFirstRenderAsync.
        // Building it here added ~40–50ms to Window construction AND made
        // that existing deferred startup path an expensive no-op.
        mainTabs.Width = ShellSidebarWidth;
        mainTabs.HorizontalAlignment = HorizontalAlignment.Left;
        mainTabs.VerticalAlignment = VerticalAlignment.Stretch;
        mainTabs.Margin = new Thickness(0, _darkTheme ? ShellTitleBarHeight : 38, 0, 0);
        Canvas.SetZIndex(mainTabs, 40);
        RootGrid.Children.Add(mainTabs);
        long tabsMs = shellPhase.ElapsedMilliseconds;

        var subNav = BuildSubNavigation();
        subNav.Margin = new Thickness(ShellSidebarWidth, 223, 0, 0);
        subNav.VerticalAlignment = VerticalAlignment.Top;
        subNav.SizeChanged += (_, _) => UpdateRowlessShellGeometry();
        RootGrid.Children.Add(subNav);
        long subNavMs = shellPhase.ElapsedMilliseconds;
        return (shellPhase, shellBackdrop, rootCreateMs, rootColumnsMs, rootLayoutMs, heroMs, tabsMs, subNavMs);
    }

    private long BuildShellScrollPhase(System.Diagnostics.Stopwatch shellPhase, Brush shellBackdrop)
    {
        _pageScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            Background = shellBackdrop,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        PageHost = new StackPanel
        {
            Padding = new Thickness(24, 1, 24, 12),
            Background = shellBackdrop,
            Spacing = 0
        };
        // Content height changes are not HWND resizes. They must respect any
        // recent real resize quiet window but must not restart its 110ms clock.
        PageHost.SizeChanged += (_, _) => SchedulePageScrollPolicyRefresh();
        PageHost.AddHandler(
            UIElement.KeyDownEvent,
            new Microsoft.UI.Xaml.Input.KeyEventHandler(OnPageHostKeyDown),
            handledEventsToo: true);
        _contentLayerHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top
        };
        ContentStack = new StackPanel { Spacing = 0 };
        _contentLayerHost.Children.Add(ContentStack);
        PageHost.Children.Add(_contentLayerHost);
        TopActions = new StackPanel { Spacing = 10, Margin = new Thickness(0) };
        PageHost.Children.Add(TopActions);
        _pageScroll.Content = PageHost;
        _pageScroll.Margin = new Thickness(ShellSidebarWidth, 223, 0, 0);
        RootGrid.Children.Add(_pageScroll);
        long hostMs = shellPhase.ElapsedMilliseconds;
        return hostMs;
    }

    private void BuildShellChromePhase(System.Diagnostics.Stopwatch shellPhase, long rootCreateMs, long rootColumnsMs, long rootLayoutMs, long heroMs, long tabsMs, long subNavMs, long hostMs)
    {
        ActionBar = new Border
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(ShellSidebarWidth, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom
        };
        ActionBar.SizeChanged += (_, _) => UpdateRowlessShellGeometry();
        RootGrid.Children.Add(ActionBar);
        UpdateRowlessShellGeometry();
        long actionMs = shellPhase.ElapsedMilliseconds;

        RootGrid.SizeChanged += (_, e) =>
        {
            // Width/height changes still update geometry; only crossing the
            // 1180px breakpoint needs a WinUI Padding property write/layout.
            // The rowless shell is the sole writer of the page padding.
            // A separate compact-padding write here used to be immediately
            // overwritten by UpdateRowlessShellGeometry on this very event,
            // causing duplicate XAML layout invalidation at the breakpoint.
            UpdateRowlessShellGeometry(e.NewSize.Width, null, e.NewSize.Height);
            // Preserve all six existing live gauges when crossing the
            // two-/three-column Overview breakpoint during window resize.
            ReflowOverviewGaugeColumns(e.NewSize.Width);
            SchedulePageScrollPolicyRefresh(fromResize: true);
        };

        AdminBadge = new TextBlock { Text = "Správce", Visibility = Visibility.Collapsed };
        long titleStartMs = shellPhase.ElapsedMilliseconds;
        AppTitleBar = new Grid
        {
            Height = _darkTheme ? ShellTitleBarHeight : 36,
            Padding = new Thickness(_darkTheme ? 20 : 12, 0, 142, 0),
            Visibility = Visibility.Collapsed
        };
        long titleBuildMs = shellPhase.ElapsedMilliseconds;
        Grid.SetColumnSpan(AppTitleBar, 2);
        Grid.SetRow(AppTitleBar, 0);
        AppTitleBar.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetZIndex(AppTitleBar, 200);
        RootGrid.Children.Add(AppTitleBar);
        long titleAttachMs = shellPhase.ElapsedMilliseconds;
        InitializeRoundedGlassWindow();
        Content = RootGrid;
        long titleSetMs = shellPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"TITLEBAR_BUILD_PHASE buildMs={titleBuildMs-titleStartMs} attachMs={titleAttachMs-titleBuildMs} setMs={titleSetMs-titleAttachMs} syncActivation=true");
        long totalMs = shellPhase.ElapsedMilliseconds;
        StartupDiagnostics.BufferInfo($"SHELL_PHASE rootCreateMs={rootCreateMs} columnsMs={rootColumnsMs - rootCreateMs} rowsMs={rootLayoutMs - rootColumnsMs} rootLayoutMs={rootLayoutMs - rootCreateMs} placeholderMs={heroMs - rootLayoutMs} heroMs={heroMs} tabsMs={tabsMs - heroMs} subNavMs={subNavMs - tabsMs} hostMs={hostMs - subNavMs} actionMs={actionMs - hostMs} tailMs={totalMs - actionMs} totalMs={totalMs}");
    }
}

