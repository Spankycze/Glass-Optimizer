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

internal sealed class OptimizerGlassBackdrop : SystemBackdrop
{
    private DesktopAcrylicController? _controller;
    private IDisposable? _elementTarget;
    private SystemBackdropConfiguration? _defaultConfiguration;
    private SystemBackdropConfiguration? _configuration;
    internal bool IsControllerReady => _controller != null;
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _elementTarget = target as IDisposable;
        if (!DesktopAcrylicController.IsSupported()) return;
        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            // Cool light-blue glass instead of the old purple/near-black cast. Keep the tint
            // deliberately weak so the real desktop acrylic remains visible through the shell.
            TintColor = Windows.UI.Color.FromArgb(255, 78, 166, 218),
            TintOpacity = MainWindow.IsSolidDarkTheme ? MainWindow.SolidDarkTintOpacity : MainWindow.GlassTintOpacity,
            LuminosityOpacity = MainWindow.IsSolidDarkTheme ? MainWindow.SolidDarkLuminosityOpacity : MainWindow.GlassLuminosityOpacity,
            // Never flash an opaque fallback surface during activation/deactivation.
            FallbackColor = Windows.UI.Color.FromArgb(0, 0, 0, 0)
        };
        _defaultConfiguration = GetDefaultSystemBackdropConfiguration(target, root);
        // WinUI owns and updates its default object on every activation transition.
        // Never pass that mutable object to a controller with an always-active material policy.
        var configuration = _configuration = new SystemBackdropConfiguration
        {
            Theme = _defaultConfiguration.Theme,
            IsHighContrast = _defaultConfiguration.IsHighContrast
        };
        // Keep acrylic visually active while a lightweight updater/toast window owns focus.
        // Otherwise Windows switches the main Optimizer backdrop to the opaque fallback color.
        configuration.IsInputActive = true;
        _controller.SetSystemBackdropConfiguration(configuration);
        _controller.AddSystemBackdropTarget(target);
    }
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnDefaultSystemBackdropConfigurationChanged(target, root);
        if (_configuration == null) return;
        var defaults = GetDefaultSystemBackdropConfiguration(target, root);
        _defaultConfiguration = defaults;
        // Focus changes notify every backdrop (including each Overview card).
        // The independent active-material policy means most notifications do
        // not change any pixel. Avoid three redundant WinRT/compositor writes
        // per native Acrylic controller unless configuration actually changed.
        if (_configuration.Theme != defaults.Theme)
            _configuration.Theme = defaults.Theme;
        if (_configuration.IsHighContrast != defaults.IsHighContrast)
            _configuration.IsHighContrast = defaults.IsHighContrast;
        if (!_configuration.IsInputActive)
            _configuration.IsInputActive = true;
    }

    internal void ReleaseDetachedElementTarget()
    {
        // SystemBackdropElement drops its C++ reference on unload. A managed projection
        // can survive until the CLR finalizer: explicitly close the detached link here
        // so its thread-affine InputObject resources are released on the XAML thread.
        var target = _elementTarget;
        _elementTarget = null;
        target?.Dispose();
    }
    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        if (_controller != null)
        {
            _controller.RemoveSystemBackdropTarget(target);
            _controller.Dispose();
            _controller = null;
        }
        _defaultConfiguration = null;
        _configuration = null;
        base.OnTargetDisconnected(target);
    }
}

public sealed partial class MainWindow
{
    private static bool UseGlassChrome => _darkTheme && !IsSolidDarkTheme;
    private static bool UseDarkAcrylicBackdrop => _darkTheme;

    internal static bool IsSolidDarkTheme => _themePreference == AppThemePreference.SolidDark;
    internal const float GlassTintOpacity = .055f;
    internal const float SolidDarkTintOpacity = .16f;
    internal const float GlassLuminosityOpacity = .16f;
    internal const float SolidDarkLuminosityOpacity = .35f;
    private static Brush? _glassPanel, _glassEdge, _glassBlue, _glassBlueEdge, _sidebarGlass;
    // Native WinUI gradient objects are immutable after construction and may be shared
    // by multiple detached cards. Keep this UI-thread-only cache bounded per theme.
    private static readonly Dictionary<ulong, Brush> GlassGradientCache = new(32);
    private static Brush GlassGradient(Windows.UI.Color top, Windows.UI.Color bottom)
    {
        static uint Argb(Windows.UI.Color c) => ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        ulong key = ((ulong)Argb(top) << 32) | Argb(bottom);
        if (GlassGradientCache.TryGetValue(key, out var existing)) return existing;
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0,0), EndPoint = new Windows.Foundation.Point(0,1) };
        brush.GradientStops.Add(new GradientStop { Color = top, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = bottom, Offset = 1 });
        if (GlassGradientCache.Count >= 128) GlassGradientCache.Clear();
        GlassGradientCache[key] = brush;
        return brush;
    }
    // Preserve the native gradient surface contract with identical low-alpha stops:
    // visually uniform glass without the old bright-to-dark banding.
    private static Brush GlassPanelBrush() => _glassPanel ??= GlassGradient(
        Windows.UI.Color.FromArgb(20, 82, 132, 164), Windows.UI.Color.FromArgb(20, 82, 132, 164));

    // Central semantic glass tokens. Keep opacity low enough that the native acrylic backdrop
    // remains visible; individual pages should not invent their own near-black surfaces.
    private static SystemBackdropElement CreateNativeGlassElement(CornerRadius radius)
    {
        var element = new SystemBackdropElement
        {
            CornerRadius = radius,
            SystemBackdrop = new OptimizerGlassBackdrop(),
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        // Native backdrop/input ownership must end on the UI thread, not in the CLR
        // finalizer. Cached cards get a fresh material when attached again.
        element.Unloaded += static (sender, _) =>
        {
            var unloaded = (SystemBackdropElement)sender;
            // WinUI may deliver a queued Unloaded after the element was reattached.
            if (unloaded.IsLoaded) return;
            var previous = unloaded.SystemBackdrop as OptimizerGlassBackdrop;
            unloaded.SystemBackdrop = null;
            previous?.ReleaseDetachedElementTarget();
        };
        element.Loaded += static (sender, _) =>
        {
            var loaded = (SystemBackdropElement)sender;
            loaded.SystemBackdrop ??= new OptimizerGlassBackdrop();
        };
        return element;
    }

    private static Brush GlassSurfaceLowBrush() => ThemeColor(16, 62, 118, 156);
    private static Brush GlassSurfaceBrush() => GlassPanelBrush();
    private static Brush GlassSurfaceElevatedBrush() => GlassGradient(
        Windows.UI.Color.FromArgb(40, 166, 224, 252), Windows.UI.Color.FromArgb(16, 54, 108, 146));
    private static Brush GlassHeroSurfaceBrush() => GlassGradient(
        Windows.UI.Color.FromArgb(36, 174, 232, 255), Windows.UI.Color.FromArgb(14, 50, 102, 144));
    private static Brush GlassDialogInnerSurfaceBrush() => ThemeColor(26, 70, 128, 166);
    private static SolidColorBrush GlassOverlayBrush(byte alpha = 64) => ThemeColor(
        (byte)Math.Clamp((int)alpha, 48, 82), 12, 42, 66);
    private static SolidColorBrush GlassTrackBrush() => ThemeColor(34, 80, 150, 194);
    private static Brush GlassBorderBrush() => GlassEdgeBrush();
    private static SolidColorBrush GlassBorderStrongBrush() => ThemeColor(102, 222, 238, 252);
    private static SolidColorBrush GlassHoverBrush() => ThemeColor(44, 104, 184, 236);
    private static SolidColorBrush GlassPressedBrush() => ThemeColor(58, 82, 158, 214);
    private static SolidColorBrush GlassAccentTintBrush() => ThemeColor(42, 98, 194, 244);

    private static Brush GlassEdgeBrush() => _glassEdge ??= BuildLiquidFresnelRimBrush(
        Windows.UI.Color.FromArgb(118, 224, 244, 255),
        Windows.UI.Color.FromArgb(52, 128, 188, 226),
        Windows.UI.Color.FromArgb(28, 74, 128, 170));
    private static Brush GlassBlueBrush() => _glassBlue ??= GlassGradient(
        Windows.UI.Color.FromArgb(94, 152, 224, 255), Windows.UI.Color.FromArgb(64, 56, 154, 238));
    private static Brush GlassBlueEdgeBrush() => _glassBlueEdge ??= BuildLiquidFresnelRimBrush(
        Windows.UI.Color.FromArgb(138, 208, 240, 255),
        Windows.UI.Color.FromArgb(96, 116, 196, 250),
        Windows.UI.Color.FromArgb(56, 68, 146, 224));

    private static Brush SidebarGlassBrush()
    {
        if (_sidebarGlass != null) return _sidebarGlass;
        var b = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0.5),
            EndPoint = new Windows.Foundation.Point(1, 0.5)
        };
        b.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(14, 14, 40, 58), Offset = 0 });
        b.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(16, 18, 50, 72), Offset = .82 });
        b.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(12, 92, 178, 224), Offset = 1 });
        _sidebarGlass = b;
        return b;
    }

    // A single restrained selection material; action buttons retain their accent.
    private static Brush? _glassNavigation;
    private static Brush GlassNavigationBrush() => _glassNavigation ??= GlassGradient(
        Windows.UI.Color.FromArgb(110, 74, 184, 242),
        Windows.UI.Color.FromArgb(62, 18, 64, 102));

    private Grid? _glassShellAppliedRoot;
    private bool _glassShellAppliedGlassChrome;


    private int _glassActivationRepairQueued;


    // Catalog lists remain stable until the cache entry itself is replaced.
    // Reuse the combined 56-item System list across navigation and XAML-cache
    // reattachment; avoid rebuilding it before every foreground navigation.
    private System.Collections.Generic.List<SpankyhoOptimizer.Models.TweakDefinition>? _cachedGlassSystemSource;
    private System.Collections.Generic.List<SpankyhoOptimizer.Models.TweakDefinition>? _cachedGlassSystemMerged;


}
