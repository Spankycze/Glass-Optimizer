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

    private static void AttachHoverMotion(FrameworkElement element, float hoverScale = 1.006f)
    {
        // Persistent controls/cards must never own compositor opacity/offset/scale animations.
        // They caused intermittent invisible Overview/sidebar content after rapid navigation.
        if (element.IsLoaded)
            ResetMotionVisual(element);
    }

    private static void AttachIosMotionTree(DependencyObject root)
    {
        // Disabled for persistent page trees. Recursive compositor event attachment made
        // reused/cached WinUI elements capable of keeping stale visual state after navigation.
        // Dialog enter/exit motion remains isolated below.
    }

    private static SpringVector3NaturalMotionAnimation CreateLiquidSpringAnimation(
        Compositor compositor,
        Vector3 finalValue,
        float dampingRatio = 0.72f,
        int periodMs = 48)
    {
        var spring = compositor.CreateSpringVector3Animation();
        spring.FinalValue = finalValue;
        spring.DampingRatio = dampingRatio;
        spring.Period = TimeSpan.FromMilliseconds(periodMs);
        return spring;
    }

    private static Brush BuildLiquidFresnelRimBrush(
        Windows.UI.Color highlightCorner,
        Windows.UI.Color midEdge,
        Windows.UI.Color shadowCorner)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(1, 1)
        };
        brush.GradientStops.Add(new GradientStop { Color = highlightCorner, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = midEdge, Offset = 0.45 });
        brush.GradientStops.Add(new GradientStop { Color = shadowCorner, Offset = 1 });
        return brush;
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
            var fromOrigin = previous.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            var toOrigin = current.TransformToVisual(RootGrid).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (Math.Abs(toOrigin.Y - fromOrigin.Y) < 2)
                return;

            if (_sidebarLiquidLens == null || !ReferenceEquals(_sidebarLiquidLens.Parent, RootGrid))
            {
                var sheenBrush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0.2, 0),
                    EndPoint = new Windows.Foundation.Point(0.8, 1)
                };
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(62, 168, 224, 255), Offset = 0 });
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(24, 62, 146, 212), Offset = 0.55 });
                sheenBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(14, 24, 72, 122), Offset = 1 });

                _sidebarLiquidLens = new Border
                {
                    IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    CornerRadius = new CornerRadius(_darkTheme ? 20 : 16),
                    BorderThickness = new Thickness(1),
                    Background = sheenBrush,
                    BorderBrush = BuildLiquidFresnelRimBrush(
                        Windows.UI.Color.FromArgb(196, 214, 244, 255),
                        Windows.UI.Color.FromArgb(98, 108, 198, 255),
                        Windows.UI.Color.FromArgb(46, 46, 124, 196)),
                    Visibility = Visibility.Collapsed
                };
                Canvas.SetZIndex(_sidebarLiquidLens, 41);
                ElementCompositionPreview.SetIsTranslationEnabled(_sidebarLiquidLens, true);
                RootGrid.Children.Add(_sidebarLiquidLens);
            }

            long gen = ++_sidebarLiquidGlideGen;
            var lens = _sidebarLiquidLens;
            lens.Width = Math.Max(40, current.ActualWidth);
            lens.Height = Math.Max(32, current.ActualHeight);
            lens.Visibility = Visibility.Visible;

            var visual = ElementCompositionPreview.GetElementVisual(lens);
            var compositor = visual.Compositor;
            visual.CenterPoint = new Vector3((float)(lens.Width / 2), (float)(lens.Height / 2), 0);
            visual.Properties.InsertVector3("Translation", new Vector3((float)fromOrigin.X, (float)fromOrigin.Y, 0));
            visual.Scale = new Vector3(1.025f, 0.965f, 1f);
            visual.Opacity = 0.88f;

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            try
            {
                batch.Completed += (sender, _) =>
                {
                    if (_sidebarLiquidGlideGen == gen && _sidebarLiquidLens != null)
                        _sidebarLiquidLens.Visibility = Visibility.Collapsed;
                    (sender as CompositionScopedBatch)?.Dispose();
                };

                var glide = CreateLiquidSpringAnimation(
                    compositor,
                    new Vector3((float)toOrigin.X, (float)toOrigin.Y, 0),
                    dampingRatio: 0.74f,
                    periodMs: 46);
                visual.StartAnimation("Translation", glide);

                var morph = CreateLiquidSpringAnimation(
                    compositor,
                    Vector3.One,
                    dampingRatio: 0.62f,
                    periodMs: 44);
                visual.StartAnimation("Scale", morph);

                var ease = CreateIosEase(compositor);
                var fade = compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0.65f, 0.65f, ease);
                fade.InsertKeyFrame(1f, 0f, ease);
                fade.Duration = TimeSpan.FromMilliseconds(260);
                visual.StartAnimation("Opacity", fade);

                batch.End();
            }
            catch
            {
                batch.Dispose();
                throw;
            }
        }
        catch
        {
            if (_sidebarLiquidLens != null)
                _sidebarLiquidLens.Visibility = Visibility.Collapsed;
        }
    }

    private static void AnimateLiquidPillEntrance(FrameworkElement pill)
    {
        if (!MotionEnabled || App.IsSmokeUi)
        {
            ResetMotionVisual(pill);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(pill, true);
        var visual = ElementCompositionPreview.GetElementVisual(pill);
        var compositor = visual.Compositor;
        float w = (float)(pill.ActualWidth > 1 ? pill.ActualWidth : 264);
        float h = (float)(pill.ActualHeight > 1 ? pill.ActualHeight : 30);
        visual.CenterPoint = new Vector3(w / 2f, h / 2f, 0);
        visual.Opacity = 0f;
        visual.Scale = new Vector3(0.90f, 0.88f, 1f);
        visual.Properties.InsertVector3("Translation", new Vector3(0, -10f, 0));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 1f, CreateIosEase(compositor));
        fade.Duration = TimeSpan.FromMilliseconds(160);
        visual.StartAnimation("Opacity", fade);

        visual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.68f, periodMs: 46));
        visual.StartAnimation("Translation", CreateLiquidSpringAnimation(compositor, Vector3.Zero, dampingRatio: 0.72f, periodMs: 46));
    }

    private static void AnimateLiquidToggleLens(ToggleSwitch toggle)
    {
        if (!MotionEnabled || App.IsSmokeUi || !toggle.IsLoaded)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(toggle);
        var compositor = visual.Compositor;
        float w = (float)(toggle.ActualWidth > 1 ? toggle.ActualWidth : 50);
        float h = (float)(toggle.ActualHeight > 1 ? toggle.ActualHeight : 32);
        visual.CenterPoint = new Vector3(w / 2f, h / 2f, 0);
        visual.Scale = new Vector3(1.09f, 0.94f, 1f);
        visual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.56f, periodMs: 38));
    }

    private static void AnimateDialogIn(FrameworkElement overlay, FrameworkElement card)
    {
        if (!MotionEnabled)
        {
            ResetMotionVisual(overlay);
            ResetMotionVisual(card);
            return;
        }

        var overlayVisual = ElementCompositionPreview.GetElementVisual(overlay);
        var cardVisual = ElementCompositionPreview.GetElementVisual(card);
        var compositor = cardVisual.Compositor;
        var ease = CreateIosEase(compositor);

        overlayVisual.Opacity = 0f;
        cardVisual.Opacity = 0f;
        cardVisual.Scale = new Vector3(0.985f, 0.985f, 1);
        cardVisual.CenterPoint = new Vector3((float)(card.ActualWidth / 2), (float)(card.ActualHeight / 2), 0);

        var overlayFade = compositor.CreateScalarKeyFrameAnimation();
        overlayFade.InsertKeyFrame(1f, 1f, ease);
        overlayFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.MicroMs + 20);

        var cardFade = compositor.CreateScalarKeyFrameAnimation();
        cardFade.InsertKeyFrame(1f, 1f, ease);
        cardFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.NormalMs);

        overlayVisual.StartAnimation("Opacity", overlayFade);
        cardVisual.StartAnimation("Opacity", cardFade);
        cardVisual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.72f, periodMs: 48));
    }

    private static void AnimateDialogOut(FrameworkElement overlay, FrameworkElement card, Action completed)
    {
        if (!MotionEnabled || !overlay.IsLoaded)
        {
            completed();
            return;
        }

        var overlayVisual = ElementCompositionPreview.GetElementVisual(overlay);
        var cardVisual = ElementCompositionPreview.GetElementVisual(card);
        var compositor = cardVisual.Compositor;
        var ease = CreateIosEase(compositor);
        cardVisual.CenterPoint = new Vector3((float)(card.ActualWidth / 2), (float)(card.ActualHeight / 2), 0);

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        try
        {
            batch.Completed += (sender, _) =>
            {
                (sender as CompositionScopedBatch)?.Dispose();
                overlay.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                    () => completed());
            };

            var overlayFade = compositor.CreateScalarKeyFrameAnimation();
            overlayFade.InsertKeyFrame(1f, 0f, ease);
            overlayFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.PopupExitMs - 25);
            overlayVisual.StartAnimation("Opacity", overlayFade);

            var cardFade = compositor.CreateScalarKeyFrameAnimation();
            cardFade.InsertKeyFrame(1f, 0f, ease);
            cardFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.PopupExitMs);
            cardVisual.StartAnimation("Opacity", cardFade);

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(1f, new Vector3(0.990f, 0.990f, 1), ease);
            scale.Duration = TimeSpan.FromMilliseconds(Ios27Motion.PopupExitMs);
            cardVisual.StartAnimation("Scale", scale);

            batch.End();
        }
        catch
        {
            batch.Dispose();
            completed();
        }
    }

    private static void AnimateSectionOut(FrameworkElement element)
    {
        // ContentStack is a persistent host. Animating the host itself can leave the next page
        // inheriting a stale compositor opacity/offset when navigation is superseded.
        // Keep page containers deterministic; motion belongs inside transient controls/dialogs.
        if (element.IsLoaded) ResetMotionVisual(element);
    }

}
