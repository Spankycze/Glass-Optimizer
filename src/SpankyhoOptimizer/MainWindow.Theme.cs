using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static AppThemePreference _themePreference = AppThemePreference.Dark;
    private static bool _darkTheme = true;
    private static AppThemePalette _themePalette = AppThemeEngine.Resolve(AppThemePreference.Dark, true);
    private static string _themeSection = "overview";
    private static readonly Dictionary<int, SolidColorBrush> BrushCache = new();
    private static readonly Dictionary<uint, SolidColorBrush> AlphaBrushCache = new();

    private static SolidColorBrush PaletteBrush(ThemeRgb color) => ThemeColor(color.R, color.G, color.B);
    private static SolidColorBrush TextPrimaryBrush() => PaletteBrush(SectionPalette.TextPrimary);
    // Dark acrylic cards need readable secondary labels regardless of the selected palette.
    // Reuse the cached solid brush; no per-row brush allocations or extra layout passes.
    private static SolidColorBrush TextSecondaryBrush() => _darkTheme
        ? ThemeColor(222, 234, 246)
        : PaletteBrush(SectionPalette.TextSecondary);
    private static SolidColorBrush SurfaceBrush() => IsSolidDarkTheme ? ThemeColor(224, 9, 18, 29) : UseGlassChrome ? ThemeColor(16,12,25,38) : PaletteBrush(SectionPalette.Surface);
    private static SolidColorBrush SurfaceElevatedBrush() => IsSolidDarkTheme ? ThemeColor(232, 16, 28, 42) : UseGlassChrome ? ThemeColor(26,34,48,63) : PaletteBrush(SectionPalette.SurfaceElevated);
    private static SolidColorBrush SurfaceAltBrush() => IsSolidDarkTheme
        ? ThemeColor(216, 13, 26, 40)
        : UseGlassChrome ? ThemeColor(12, 13, 26, 40) : PaletteBrush(SectionPalette.SurfaceAlt);
    private static SolidColorBrush BorderThemeBrush() => PaletteBrush(SectionPalette.Border);
    private static SolidColorBrush ThemeColor(byte r, byte g, byte b)
    {
        int key = (r << 16) | (g << 8) | b;
        if (BrushCache.TryGetValue(key, out var cached)) return cached;
        var brush = new SolidColorBrush(ColorHelper.FromArgb(255, r, g, b));
        BrushCache[key] = brush;
        return brush;
    }

    private static SolidColorBrush ThemeColor(byte a, byte r, byte g, byte b)
    {
        if (a == 255) return ThemeColor(r, g, b);
        uint key = ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        if (AlphaBrushCache.TryGetValue(key, out var cached)) return cached;
        var brush = new SolidColorBrush(ColorHelper.FromArgb(a, r, g, b));
        AlphaBrushCache[key] = brush;
        return brush;
    }

    private static SolidColorBrush ButtonVioletBrush() => PaletteBrush(SectionPalette.PrimaryButton);
    private static SolidColorBrush ButtonVioletSoftBrush() => UseGlassChrome ? GlassAccentTintBrush() : PaletteBrush(SectionPalette.PrimaryButtonSoft);
    private static SolidColorBrush ButtonVioletBorderBrush() => PaletteBrush(SectionPalette.PrimaryButtonBorder);
    private static SolidColorBrush AccentBrush() => PaletteBrush(SectionPalette.Accent);
    private static SolidColorBrush AccentSoftBrush() => UseGlassChrome ? GlassAccentTintBrush() : PaletteBrush(SectionPalette.AccentSoft);
    private static SolidColorBrush SuccessBrush() => PaletteBrush(_themePalette.Success);
    private static SolidColorBrush WarningBrush() => PaletteBrush(_themePalette.Warning);
    private static SolidColorBrush InfoBrush() => PaletteBrush(SectionPalette.Info);
    private static SolidColorBrush ProgressBrush() => PaletteBrush(SectionPalette.Info);
    private static SolidColorBrush OnAccentTextBrush() => ThemeColor(255, 255, 255);
    private static SolidColorBrush DialogOverlayBrush(byte alpha = 118) =>
        _darkTheme
            ? ThemeColor((byte)Math.Min(104, (int)alpha), 8, 28, 44)
            : ThemeColor((byte)Math.Min(108, (int)alpha), 16, 24, 40);
    private static SolidColorBrush NetworkAccentBrush() => UseNeutralSectionChrome ? ThemeColor(192,192,192) : _themePreference switch
    {
        AppThemePreference.RedPerformance => ThemeColor(190, 108, 112),
        AppThemePreference.PurpleAccent => ThemeColor(126, 112, 190),
        AppThemePreference.Light => ThemeColor(2, 132, 199),
        _ => ThemeColor(36, 210, 255)
    };

    // Semantic telemetry colors live in the theme layer so Overview/graphs never own raw RGB values.
    // Graphite Dark preserves the current visual exactly; other themes get restrained theme-aware variants.
    private static SolidColorBrush RamMetricBrush() => _darkTheme ? ThemeColor(191,153,255) : ThemeColor(141,104,41);
    private static void ResetThemeBrushCaches()
    {
        GlassGradientCache.Clear();
        ReferenceSurfaceCache.Clear();
        ReferenceIconChipCache.Clear();
        _referenceRimBrush = null;
        _sectionDarkCardBackground = null;
        _sectionDarkBorder = null;
        _sectionDarkHeaderBackground = null;
        _overviewCardBackground = null;
        _overviewNeonBorder = null;
        _sidebarActiveBackground = null;
        _sidebarInactiveBackground = null;
        _sidebarHoverBackground = null;
        _sidebarActiveBorder = null;
        _sidebarInactiveBorder = null;
        _glassPanel = null;
        _glassEdge = null;
        _glassBlue = null;
        _glassBlueEdge = null;
        _sidebarGlass = null;
        _glassNavigation = null;
        _dialogModalCardBrush = null;
        _dialogModalBodyBrush = null;
    }

    private static void ApplyThemeResources()
    {
        if (Application.Current?.Resources is not ResourceDictionary resources) return;
        ApplyToggleOnThemeResources(resources);
        ApplyToggleOffThemeResources(resources);
        ApplySelectionThemeResources(resources);
        ApplyAccentThemeResources(resources);
    }

    // One visual language for all native WinUI toggles and the NIC custom track.
    // The screenshot reference is a vivid sky-blue 44x22 capsule with a white knob;
    // the ON/OFF text remains managed by each existing section.
    private static Brush? _unifiedToggleOnTrack, _unifiedToggleOffTrack;

    private static Brush UnifiedToggleOnTrack() => _unifiedToggleOnTrack ??= GlassGradient(
        Windows.UI.Color.FromArgb(244, 102, 207, 249),
        Windows.UI.Color.FromArgb(237, 37, 156, 229));

    private static Brush UnifiedToggleOffTrack() => _unifiedToggleOffTrack ??= GlassGradient(
        Windows.UI.Color.FromArgb(67, 91, 127, 160),
        Windows.UI.Color.FromArgb(48, 35, 71, 108));

    private static void ApplyToggleOnThemeResources(ResourceDictionary resources)
    {
        // Native WinUI ToggleSwitch style requires SolidColorBrush values for
        // its theme resources; assigning LinearGradientBrush crashes XAML's
        // visual-size smoke with STATUS_STOWED_EXCEPTION (0xC000027B).
        // The custom NIC switch may still use the gradient from the screenshot.
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOn", ThemeColor(62, 183, 237));
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOnPointerOver", ThemeColor(82, 199, 247));
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOnPressed", ThemeColor(38, 160, 224));
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOnDisabled", ThemeColor(112, 85, 168, 207));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOn", ThemeColor(158, 116, 207, 250));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOnPointerOver", ThemeColor(190, 150, 225, 253));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOnPressed", ThemeColor(168, 94, 184, 244));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOnDisabled", ThemeColor(75, 112, 188, 225));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOn", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOnPointerOver", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOnPressed", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOnDisabled", ThemeColor(211, 227, 239));
    }

    private static void ApplyToggleOffThemeResources(ResourceDictionary resources)
    {
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOff", ThemeColor(64, 66, 102, 137));
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOffPointerOver", ThemeColor(83, 82, 123, 157));
        SetOwnedThemeBrush(resources, "ToggleSwitchFillOffPressed", ThemeColor(97, 72, 112, 152));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOff", ThemeColor(96, 130, 171, 209));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOffPointerOver", ThemeColor(135, 145, 196, 228));
        SetOwnedThemeBrush(resources, "ToggleSwitchStrokeOffPressed", ThemeColor(115, 122, 180, 214));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOff", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOffPointerOver", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOffPressed", ThemeColor(255, 255, 255));
        SetOwnedThemeBrush(resources, "ToggleSwitchKnobFillOffDisabled", ThemeColor(211, 227, 239));
    }

    private static void ApplySelectionThemeResources(ResourceDictionary resources)
    {
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillChecked", ButtonVioletBrush());
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillCheckedPointerOver", AccentBrush());
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillCheckedPressed", ButtonVioletBorderBrush());
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeChecked", ButtonVioletBorderBrush());
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", AccentBrush());
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPressed", ButtonVioletBorderBrush());
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFill", ButtonVioletBrush());
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFillPointerOver", AccentBrush());
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFillPressed", ButtonVioletBorderBrush());
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedStroke", ButtonVioletBorderBrush());
    }

    private static void ApplyAccentThemeResources(ResourceDictionary resources)
    {
        resources["AccentFillColorDefault"] = Windows.UI.Color.FromArgb(255, _themePalette.PrimaryButton.R, _themePalette.PrimaryButton.G, _themePalette.PrimaryButton.B);
        resources["AccentFillColorSecondary"] = Windows.UI.Color.FromArgb(255, _themePalette.Accent.R, _themePalette.Accent.G, _themePalette.Accent.B);
        resources["AccentFillColorTertiary"] = Windows.UI.Color.FromArgb(255, _themePalette.PrimaryButtonBorder.R, _themePalette.PrimaryButtonBorder.G, _themePalette.PrimaryButtonBorder.B);
        resources["AccentFillColorDisabled"] = Windows.UI.Color.FromArgb(102, _themePalette.PrimaryButton.R, _themePalette.PrimaryButton.G, _themePalette.PrimaryButton.B);
        ApplyNeutralControlResources(resources);
    }


    // Shared section chrome follows the Overview visual language in dark mode.
    // Cache the immutable gradient brushes because these helpers are hit by nearly every section row/card.
    private static Brush? _sectionDarkCardBackground;
    private static Brush? _sectionDarkBorder;
    private static Brush? _sectionDarkHeaderBackground;


}
