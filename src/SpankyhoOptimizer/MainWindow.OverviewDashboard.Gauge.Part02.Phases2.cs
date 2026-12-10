using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ApplyTitleBarCaptionColorStagePhase(int stage)
    {
        var captionWindow = _cachedCaptionAppWindow ??
            Microsoft.UI.Windowing.AppWindow.GetFromWindowId(
                Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_windowHandle));
        _cachedCaptionAppWindow = captionWindow;
        var captionBar = _cachedCaptionTitleBar ?? captionWindow.TitleBar;
        _cachedCaptionTitleBar = captionBar;
        var transparent = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        var captionFg = Windows.UI.Color.FromArgb(255, _themePalette.TextPrimary.R, _themePalette.TextPrimary.G, _themePalette.TextPrimary.B);
        var captionInactive = Windows.UI.Color.FromArgb(255, _themePalette.TextSecondary.R, _themePalette.TextSecondary.G, _themePalette.TextSecondary.B);
        var captionHover = Windows.UI.Color.FromArgb(48, _themePalette.SurfaceElevated.R, _themePalette.SurfaceElevated.G, _themePalette.SurfaceElevated.B);
        var captionPressed = Windows.UI.Color.FromArgb(76, _themePalette.Border.R, _themePalette.Border.G, _themePalette.Border.B);

        switch (stage)
        {
            case 0:
                captionBar.BackgroundColor = transparent;
                captionBar.ForegroundColor = captionFg;
                captionBar.InactiveBackgroundColor = transparent;
                captionBar.InactiveForegroundColor = captionInactive;
                break;
            case 1:
                captionBar.ButtonBackgroundColor = transparent;
                captionBar.ButtonInactiveBackgroundColor = transparent;
                captionBar.ButtonForegroundColor = captionFg;
                captionBar.ButtonInactiveForegroundColor = captionInactive;
                break;
            case 2:
                captionBar.ButtonHoverBackgroundColor = captionHover;
                captionBar.ButtonHoverForegroundColor = captionFg;
                captionBar.ButtonPressedBackgroundColor = captionPressed;
                captionBar.ButtonPressedForegroundColor = captionFg;
                // Startup colors are fully installed after the third stage.
                // Future focus changes need no new WinRT writes unless the
                // actual palette changes or native caption extension is lost.
                _appliedNativeCaptionColors =
                    (Foreground: captionFg, Inactive: captionInactive,
                     Hover: captionHover, Pressed: captionPressed);
                _nativeCaptionColorApplyCount++;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown titlebar color stage");
        }
    }
}

