using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static void ApplyNeutralControlResourcesPhase(ResourceDictionary resources)
    {
        SetOwnedThemeBrush(resources, "ButtonForegroundDisabled", _darkTheme ? ThemeColor(205,216,224) : ThemeColor(95,95,95));
        SetOwnedThemeBrush(resources, "AccentButtonForegroundDisabled", _darkTheme ? ThemeColor(205,216,224) : ThemeColor(95,95,95));
        SetOwnedThemeBrush(resources, "ButtonBackgroundDisabled", _darkTheme ? ThemeColor(24,42,82,104) : ThemeColor(240,240,240));
        SetOwnedThemeBrush(resources, "AccentButtonBackgroundDisabled", _darkTheme ? ThemeColor(28,48,92,116) : ThemeColor(240,240,240));
        SetOwnedThemeBrush(resources, "ButtonBorderBrushDisabled", _darkTheme ? ThemeColor(52,92,146,176) : ThemeColor(200,200,200));
        if (!_darkTheme) return;
        resources["AccentFillColorDefault"] = Windows.UI.Color.FromArgb(255,29,127,231);
        resources["AccentFillColorSecondary"] = Windows.UI.Color.FromArgb(255,61,129,177);
        resources["AccentFillColorTertiary"] = Windows.UI.Color.FromArgb(255,31,83,124);
        resources["AccentFillColorDisabled"] = Windows.UI.Color.FromArgb(102,44,107,154);
        // ToggleSwitch colors are owned ONLY by ApplyToggleOn/OffThemeResources:
        // do not overwrite their sky-blue reference style from this fallback.
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", ThemeColor(125,183,223));
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeCheckedPressed", ThemeColor(49,115,159));
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFillPressed", ThemeColor(31,83,124));
        // Never replace the shared ToggleSwitch track/knob while applying
        // theme-neutral button, checkbox and radio resources.
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillChecked", ThemeColor(29,127,231));
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillCheckedPointerOver", ThemeColor(61,129,177));
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundFillCheckedPressed", ThemeColor(31,83,124));
        SetOwnedThemeBrush(resources, "CheckBoxCheckBackgroundStrokeChecked", ThemeColor(99,161,212));
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFill", ThemeColor(29,127,231));
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedFillPointerOver", ThemeColor(61,129,177));
        SetOwnedThemeBrush(resources, "RadioButtonOuterEllipseCheckedStroke", ThemeColor(99,161,212));
    }
}
