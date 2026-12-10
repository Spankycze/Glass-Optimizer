using System;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static class Ios27Motion
    {
        public const int MicroMs = 110;
        public const int NormalMs = 170;
        public const int PopupExitMs = 155;
    }

    private static bool MotionEnabled => UiMotionSettingsService.EffectiveEnabled;

    private static CubicBezierEasingFunction CreateIosEase(Compositor compositor)
        => compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 1f), new Vector2(0.36f, 1f));

    private static CubicBezierEasingFunction CreateIosSpringEase(Compositor compositor)
        => compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1.18f), new Vector2(0.30f, 1f));

    private static void ResetMotionVisual(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        // Never assign Visual.Offset on XAML-owned visuals: XAML layout owns that value.
        // Only stop any handoff animation so layout immediately regains control.
        visual.StopAnimation("Offset");
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        // Native Composition property writes are comparatively expensive. Most
        // persistent navigation elements are already in their resting state.
        if (visual.Scale != Vector3.One) visual.Scale = Vector3.One;
        if (visual.Opacity != 1f) visual.Opacity = 1f;
    }


    private Border? _sidebarLiquidLens;
    private long _sidebarLiquidGlideGen;

    private void AnimateSidebarLiquidGlide(Button previous, Button current)
    {
        if (!MotionEnabled || App.IsSmokeUi || RootGrid == null ||
            !previous.IsLoaded || !current.IsLoaded ||
            previous.ActualHeight <= 1 || current.ActualHeight <= 1)
            return;

        try
        {
            var (originsHandled, fromOrigin, toOrigin) = AnimateSidebarOriginsPhase(previous, current);
            if (originsHandled) return;
            long gen = AnimateSidebarLensPhase(current, fromOrigin);
            AnimateSidebarMotionPhase(gen, fromOrigin, toOrigin);
        }
        catch
        {
            if (_sidebarLiquidLens != null)
                _sidebarLiquidLens.Visibility = Visibility.Collapsed;
        }
    }


}
