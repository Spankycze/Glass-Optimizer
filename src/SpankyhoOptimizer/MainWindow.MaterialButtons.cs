using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
namespace SpankyhoOptimizer;
public sealed partial class MainWindow
{
    // Keep action buttons genuinely translucent: visible purple or blue comes
    // from Windows wallpaper THROUGH glass, not an opaque purple button fill.
    // The actual requested ON/OFF switch treatment is controlled separately.
    private static readonly FontFamily UiButtonFont = new("Segoe UI Variable Text, Segoe UI");
    private static Brush? _blueSecondarySurface;
    private static Brush? _blueSecondaryEdge;
    private static Brush? _bluePrimaryHoverSurface;
    private static Brush? _glassDisabledSurface;
    private static Brush? _glassDisabledEdge;
    private static Brush BlueActionSurface(bool primary) => primary
        ? GlassBlueBrush()
        : _blueSecondarySurface ??= GlassGradient(
            Windows.UI.Color.FromArgb(66, 116, 194, 242),
            Windows.UI.Color.FromArgb(34, 38, 110, 168));

    private static Brush BluePrimaryHoverSurface() =>
        _bluePrimaryHoverSurface ??= GlassGradient(
            Windows.UI.Color.FromArgb(108, 138, 208, 252),
            Windows.UI.Color.FromArgb(62, 46, 132, 204));

    private static Brush GlassDisabledSurface() =>
        _glassDisabledSurface ??= GlassGradient(
            Windows.UI.Color.FromArgb(30, 128, 146, 168),
            Windows.UI.Color.FromArgb(18, 64, 78, 96));

    private static Brush GlassDisabledEdge() =>
        _glassDisabledEdge ??= BuildLiquidFresnelRimBrush(
            Windows.UI.Color.FromArgb(56, 168, 186, 208),
            Windows.UI.Color.FromArgb(34, 108, 126, 148),
            Windows.UI.Color.FromArgb(20, 74, 88, 108));

    private static Brush BlueActionEdge(bool primary) => primary
        ? GlassBlueEdgeBrush()
        : _blueSecondaryEdge ??= BuildLiquidFresnelRimBrush(
            Windows.UI.Color.FromArgb(124, 182, 226, 252),
            Windows.UI.Color.FromArgb(72, 104, 174, 224),
            Windows.UI.Color.FromArgb(42, 58, 122, 178));

    private static void ApplyMaterialButtonAppearance(Button button, bool primary = false)
    {
        button.CornerRadius = new CornerRadius(UseGlassChrome ? 15 : 11);
        button.FontFamily = UiButtonFont;
        button.FontSize = 12.5;
        button.MinHeight = 36;
        button.Padding = new Thickness(15, 7, 15, 7);
        button.BorderThickness = new Thickness(1);
        button.Foreground = TextPrimaryBrush();
        button.UseSystemFocusVisuals = true;
        AttachHoverMotion(button, primary ? 1.012f : 1.008f);
        button.FontWeight = FontWeights.SemiBold;

        if (_darkTheme)
        {
            button.Background = BlueActionSurface(primary);
            button.BorderBrush = BlueActionEdge(primary);
            // Preserve translucent glass in every visual state.
            button.Resources["ButtonBackground"] = BlueActionSurface(primary);
            button.Resources["ButtonBackgroundPointerOver"] = primary
                ? BluePrimaryHoverSurface() : GlassHoverBrush();
            button.Resources["ButtonBackgroundPressed"] = GlassPressedBrush();
            button.Resources["ButtonBackgroundDisabled"] = GlassDisabledSurface();
            button.Resources["ButtonBorderBrush"] = BlueActionEdge(primary);
            button.Resources["ButtonBorderBrushPointerOver"] = GlassBlueEdgeBrush();
            button.Resources["ButtonBorderBrushPressed"] = GlassEdgeBrush();
            button.Resources["ButtonBorderBrushDisabled"] = GlassDisabledEdge();
            button.Resources["ButtonForegroundDisabled"] = TextSecondaryBrush();
        }
        else
        {
            button.Background = primary ? ThemeColor(132, 199, 245) : ThemeColor(225, 241, 255);
            button.BorderBrush = primary ? ThemeColor(73, 150, 212) : ThemeColor(146, 195, 230);
            button.Resources["ButtonBackgroundPointerOver"] = primary
                ? ThemeColor(108, 187, 239) : ThemeColor(207, 233, 252);
            button.Resources["ButtonBackgroundPressed"] = ThemeColor(179, 218, 244);
            button.Resources["ButtonBorderBrushPointerOver"] = ThemeColor(61, 153, 215);
            button.Resources["ButtonBorderBrushPressed"] = ThemeColor(83, 159, 211);
        }
        button.Resources["ButtonForegroundPointerOver"] = TextPrimaryBrush();
        button.Resources["ButtonForegroundPressed"] = TextPrimaryBrush();
    }
}