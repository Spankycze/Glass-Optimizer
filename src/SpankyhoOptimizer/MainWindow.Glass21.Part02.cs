using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void UpdateGlassShell()
    {
        bool glass = UseGlassChrome;
        if (ReferenceEquals(_glassShellAppliedRoot, RootGrid) && _glassShellAppliedGlassChrome == glass)
            return;

        AppTitleBar.Background = glass ? ThemeColor(0,0,0,0) : BuildCustomTitleBarBackground();
        AppTitleBar.Height = glass ? 44 : 36;
        if (AppTitleBar.Children.Count > 0 && AppTitleBar.Children[0] is StackPanel brand)
        {
            foreach (var child in brand.Children)
            {
                if (child is Image logo) { logo.Width = glass ? 24 : 20; logo.Height = glass ? 24 : 20; }
                if (child is TextBlock text && text.Text.StartsWith("Glass Optimizer", StringComparison.Ordinal)) text.FontSize = glass ? 15.5 : 12.8;
            }
        }
        AppTitleBar.Padding = new Thickness(glass ? 20 : 12, 0, 142, 0);
        if (_topUpdaterPill != null)
        {
            _topUpdaterPill.Height = glass ? TopUpdaterPillHeightGlass : TopUpdaterPillHeightCompact;
            _topUpdaterPill.Margin = new Thickness(glass ? 122 : 130, 0, 0, 0);
        }
        RootGrid.Background = glass ? ThemeColor(0,0,0,0) : SurfaceAltBrush();
        _pageScroll.Background = ThemeColor(0,0,0,0);
        PageHost.Background = ThemeColor(0,0,0,0);
        if (_mainTabsShell != null)
        {
            _mainTabsShell.Background = glass ? SidebarGlassBrush() : SurfaceAltBrush();
            _mainTabsShell.Width = ShellSidebarWidth;
            _mainTabsShell.Margin = new Thickness(0, glass ? ShellTitleBarHeight : 38, 0, 0);
            _mainTabsShell.Padding = new Thickness(glass ? 8 : 10, glass ? 14 : 16, glass ? 8 : 10, 14);
            CategoryBar.Spacing = glass ? 4 : 4;
            foreach (var button in _categoryButtons.Values) ApplyGlassNavigationGeometry(button, glass);
            _mainTabsShell.BorderBrush = glass ? ThemeColor(0,0,0,0) : BorderThemeBrush();
            _mainTabsShell.BorderThickness = glass ? new Thickness(0) : new Thickness(0,0,1,0);
        }

        _glassShellAppliedRoot = RootGrid;
        _glassShellAppliedGlassChrome = glass;
    }

    private void QueueGlassActivationRepair()
    {
        if (_windowLifetimeCts.IsCancellationRequested || !UseGlassChrome) return;

        // Activated already applies DWM/titlebar policy once. Reapplying the
        // native window region twice more on the same focus event synchronously
        // blocks the WinUI input thread and delays dragging the main window.
        // XAML shell visuals do not change merely because focus changes:
        // retain cached brushes and geometry unless theme/root actually changed.
        UpdateGlassShell();

        if (System.Threading.Interlocked.Exchange(ref _glassActivationRepairQueued, 1) != 0)
            return;

        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                // Closed may run after this repair was queued; never touch its disposed native window.
                if (_windowLifetimeCts.IsCancellationRequested) return;
                bool rebound = false;
                if (SystemBackdrop is not OptimizerGlassBackdrop backdrop ||
                    (DesktopAcrylicController.IsSupported() && !backdrop.IsControllerReady))
                {
                    SystemBackdrop = null;
                    SystemBackdrop = new OptimizerGlassBackdrop();
                    rebound = true;
                }

                // Only a genuinely recreated backdrop requires an extra native
                // region restoration; ordinary activation was already repaired
                // synchronously by ApplyWindowTitleBarTheme.
                if (rebound)
                {
                    UpdateGlassShell();
                    ApplyNativeGlassWindowShape();
                    LogService.Info("window", "GLASS_ACTIVATION_REPAIR_OK rebound=true");
                }
            }
            catch (Exception ex)
            {
                LogService.Error("window", "Glass activation repair failed", ex);
            }
            finally
            {
                System.Threading.Volatile.Write(ref _glassActivationRepairQueued, 0);
            }
        }))
        {
            System.Threading.Volatile.Write(ref _glassActivationRepairQueued, 0);
        }
    }

    private static void VerifyGlassSemanticSurfaceContract()
    {
        if (!UseGlassChrome) return;

        static void CheckSolid(Brush brush, string name, byte maxAlpha)
        {
            if (brush is not SolidColorBrush solid)
                throw new InvalidOperationException($"Glass semantic surface {name} must be a SolidColorBrush.");
            if (solid.Color.A > maxAlpha)
                throw new InvalidOperationException($"Glass semantic surface {name} is too opaque: alpha={solid.Color.A}.");
            if (solid.Color.A > 0 && ((solid.Color.R + solid.Color.G + solid.Color.B) / 3) < 24)
                throw new InvalidOperationException($"Glass semantic surface {name} drifted to near-black.");
        }

        static void CheckGradient(Brush brush, string name, byte maxAlpha)
        {
            if (brush is not LinearGradientBrush gradient || gradient.GradientStops.Count == 0)
                throw new InvalidOperationException($"Glass semantic surface {name} must be a gradient.");
            foreach (var stop in gradient.GradientStops)
            {
                if (stop.Color.A > maxAlpha)
                    throw new InvalidOperationException($"Glass semantic surface {name} is too opaque: alpha={stop.Color.A}.");
                if (stop.Color.A > 0 && ((stop.Color.R + stop.Color.G + stop.Color.B) / 3) < 24)
                    throw new InvalidOperationException($"Glass semantic surface {name} drifted to near-black.");
            }
        }

        CheckSolid(GlassSurfaceLowBrush(), "surface-low", 64);
        CheckGradient(GlassSurfaceBrush(), "surface", 72);
        CheckGradient(GlassSurfaceElevatedBrush(), "surface-elevated", 80);
        CheckGradient(GlassHeroSurfaceBrush(), "hero", 80);
        CheckSolid(GlassDialogInnerSurfaceBrush(), "dialog-inner", 72);
        CheckSolid(GlassOverlayBrush(), "overlay", 96);
        CheckSolid(GlassTrackBrush(), "track", 72);
        CheckSolid(GlassHoverBrush(), "hover", 72);
        CheckSolid(GlassPressedBrush(), "pressed", 80);
        CheckGradient(GlassBlueBrush(), "primary-action", 96);
        CheckGradient(GlassBlueEdgeBrush(), "primary-action-edge", 140);

        if (DialogModalCardBrush() is not AcrylicBrush acrylic ||
            acrylic.TintOpacity != 0 || acrylic.TintLuminosityOpacity != 0 || acrylic.FallbackColor.A > 96)
            throw new InvalidOperationException("Dialog must preserve background colors without adding a dark tint.");

        LogService.Info("visual-qa", "GLASS_SEMANTIC_SURFACE_CONTRACT_OK");
    }

    private void VerifyGlassBackdropLifecycle()
    {
        if (!UseGlassChrome) return;
        static void Transparent(Brush? brush, string name)
        {
            if (brush is not SolidColorBrush { Color.A: 0 })
                throw new InvalidOperationException($"Glass backdrop blocked by {name}: {brush?.GetType().Name}.");
        }
        if (SystemBackdrop is not OptimizerGlassBackdrop)
            throw new InvalidOperationException("Native glass backdrop missing.");
        VerifyRoundedGlassWindow();
        VerifyGlassSemanticSurfaceContract();
        Transparent(BuildShellBackdrop(), "initial/rebuilt shell");
        UpdateGlassShell();
        bool completed = _shellFirstPaintCompleted;
        try
        {
            _shellFirstPaintCompleted = false;
            CompleteDeferredShellBackdrop();
            Transparent(RootGrid.Background, "root after deferred paint");
            Transparent(_pageScroll.Background, "scroll after deferred paint");
            Transparent(PageHost.Background, "page after deferred paint");
            if (_mainTabsShell?.Background is not LinearGradientBrush sidebar ||
                sidebar.GradientStops.Any(stop => stop.Color.A == 255))
                throw new InvalidOperationException("Sidebar blocks native glass.");
        }
        finally { _shellFirstPaintCompleted = completed; }
        LogService.Info("performance", "GLASS_BACKDROP_LIFECYCLE_SMOKE_OK native=true transparent=true deferred=true");
    }

    private static void ApplyGlassNavigationGeometry(Button button, bool glass)
    {
        button.MinHeight = glass ? 48 : 36;
        button.Padding = glass ? new Thickness(8,6,8,6) : new Thickness(8,3,8,3);
        button.CornerRadius = new CornerRadius(glass ? 20 : 16);
        if (button.Content is StackPanel row && row.Children.Count > 1)
        {
            row.Spacing = glass ? 11 : 9;
            if (row.Children[0] is Grid icon) {
                icon.Width = 30; icon.Height = 30;
                foreach (var visual in icon.Children)
                    if (visual is Image image) { image.Width = 28; image.Height = 28; image.Opacity = 1; }
            }
            if (row.Children[1] is TextBlock text) { text.Tag = "UiNavigationSize"; text.FontSize = UiFontSize("UiNavigationSize"); text.MaxWidth = glass ? 122 : 112; }
        }
    }

    private System.Collections.Generic.List<SpankyhoOptimizer.Models.TweakDefinition> GlassSystemTweaks(System.Collections.Generic.List<SpankyhoOptimizer.Models.TweakDefinition> system)
    {
        if (ReferenceEquals(_cachedGlassSystemSource, system) && _cachedGlassSystemMerged != null)
            return _cachedGlassSystemMerged;
        var supplements = SpankyhoOptimizer.Services.CatalogService.GetGlassSystemSupplementTweaks();
        var result = new System.Collections.Generic.List<SpankyhoOptimizer.Models.TweakDefinition>(system.Count + supplements.Count);
        result.AddRange(system);
        foreach (var tweak in supplements)
            result.Add(tweak);
        _cachedGlassSystemSource = system;
        _cachedGlassSystemMerged = result;
        return result;
    }

    private static string GlassSystemGroup(SpankyhoOptimizer.Models.TweakDefinition t) => t.Id switch
    {
        "ui.taskanim" or "ui.transparency" or "sys.gamedvr" => "Windows",
        "privacy.telemetry" or "privacy.adid" or "privacy.tailored" or "privacy.activity" => "Soukromí",
        "sys.wpbt" or "sys.hibernation" or "ui.endtask" or "ui.copydetails" or "ui.mergeconflicts" or
        "ui.persistfolders" or "ui.mostused" or "privacy.languageweb" or "privacy.scoobe" => "Windows 26H2",
        _ => t.Group == "Windows" ? "Další nastavení Windows" : t.Group
    };

    private static int GlassSystemOrder(SpankyhoOptimizer.Models.TweakDefinition t) => t.Id switch
    {
        "ui.taskanim" => 0, "ui.transparency" => 1, "sys.gamedvr" => 2,
        "privacy.telemetry" => 4, "privacy.adid" => 5, "privacy.tailored" => 6, "privacy.activity" => 7, _ => 8
    };

    private static Grid CreateGlassGroupGrid()
    {
        var grid = new Grid { Tag = "glass-groups", ColumnSpacing = 14, RowSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(new StackPanel { Spacing = 14 });
        grid.Children.Add(new StackPanel { Spacing = 14 });
        grid.SizeChanged += (_, _) => ArrangeGlassGroups(grid);
        return grid;
    }

    private static void ArrangeGlassGroups(Grid grid)
    {
        bool wide = grid.ActualWidth >= 760;
        // No native GridLength/attached-property writes until the layout
        // actually crosses its breakpoint. Unconditional setters during
        // SizeChanged can cause redundant WinUI measure/arrange cycles.
        var targetWidth = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        if (!grid.ColumnDefinitions[1].Width.Equals(targetWidth))
            grid.ColumnDefinitions[1].Width = targetWidth;
        if (grid.Children[1] is FrameworkElement right)
        {
            int row = wide ? 0 : 1;
            int column = wide ? 1 : 0;
            if (Grid.GetRow(right) != row) Grid.SetRow(right, row);
            if (Grid.GetColumn(right) != column) Grid.SetColumn(right, column);
        }
    }

    private static void AttachVirtualGroup(Panel target, UIElement group)
    {
        if (target is Grid { Tag: "glass-groups" } grid)
        {
            var left = (StackPanel)grid.Children[0];
            var right = (StackPanel)grid.Children[1];
            (left.Children.Count <= right.Children.Count ? left : right).Children.Add(group);
        }
        else target.Children.Add(group);
    }
}
