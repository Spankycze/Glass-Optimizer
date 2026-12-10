using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ApplyWindowTitleBarThemePhase(System.Diagnostics.Stopwatch sw)
    {
        try
        {
            IntPtr hwnd = _windowHandle != IntPtr.Zero ? _windowHandle : WindowNative.GetWindowHandle(this);
            AppWindow appWindow = _cachedCaptionAppWindow ??
                AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _cachedCaptionAppWindow = appWindow;
            var tb = _cachedCaptionTitleBar ?? appWindow.TitleBar;
            _cachedCaptionTitleBar = tb;
            var transparent = ColorHelper.FromArgb(0, 0, 0, 0);
            var titleFg = ColorHelper.FromArgb(255, _themePalette.TextPrimary.R, _themePalette.TextPrimary.G, _themePalette.TextPrimary.B);
            var inactiveFg = ColorHelper.FromArgb(255, _themePalette.TextSecondary.R, _themePalette.TextSecondary.G, _themePalette.TextSecondary.B);
            var hoverBg = ColorHelper.FromArgb(48, _themePalette.SurfaceElevated.R, _themePalette.SurfaceElevated.G, _themePalette.SurfaceElevated.B);
            var pressedBg = ColorHelper.FromArgb(76, _themePalette.Border.R, _themePalette.Border.G, _themePalette.Border.B);

            bool extensionChanged = !tb.ExtendsContentIntoTitleBar;
            if (extensionChanged)
                tb.ExtendsContentIntoTitleBar = true;

            var signature = (Foreground: titleFg, Inactive: inactiveFg,
                Hover: hoverBg, Pressed: pressedBg);
            bool colorsChanged = extensionChanged ||
                _appliedNativeCaptionColors is not { } previous ||
                !previous.Equals(signature);
            if (colorsChanged)
            {
                // DWM handles active/inactive titlebar transitions using the
                // values already set below; activation must not resend the same
                // 12 expensive native WinRT writes for an unchanged palette.
                tb.BackgroundColor = transparent;
                tb.ForegroundColor = titleFg;
                tb.ButtonBackgroundColor = transparent;
                tb.ButtonInactiveBackgroundColor = transparent;
                tb.ButtonForegroundColor = titleFg;
                tb.ButtonInactiveForegroundColor = inactiveFg;
                tb.ButtonHoverBackgroundColor = hoverBg;
                tb.ButtonHoverForegroundColor = titleFg;
                tb.ButtonPressedBackgroundColor = pressedBg;
                tb.ButtonPressedForegroundColor = titleFg;
                tb.InactiveBackgroundColor = transparent;
                tb.InactiveForegroundColor = inactiveFg;
                _appliedNativeCaptionColors = signature;
                _nativeCaptionColorApplyCount++;
            }
            else
            {
                _nativeCaptionColorSkipCount++;
            }

            // Keep native glass/rounded-corner policy repair on a real
            // activation, even when colors are already correct.
            ApplyNativeGlassWindowShape();
            _startupTitlebarNativeApplied = false;
            _startupTitlebarThemeCompleted = true;
            LogService.Info("performance",
                $"TITLEBAR_CUSTOM_THEME_APPLY colorsChanged={colorsChanged} extended={extensionChanged} totalMs={sw.ElapsedMilliseconds}");
        }
        catch (Exception ex)
        {
            LogService.Error("theme", "Custom titlebar styling failed", ex);
        }
    }
}
