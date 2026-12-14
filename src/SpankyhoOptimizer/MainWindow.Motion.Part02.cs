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

    private static void AnimateLiquidPillEntrance(FrameworkElement pill)
    {
        if (!MotionEnabled || App.IsSmokeUi)
        {
            ResetMotionVisual(pill);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(pill, true);
        var visual = ElementCompositionPreview.GetElementVisual(pill);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.StopAnimation("Translation");
        var compositor = visual.Compositor;
        float w = (float)(pill.ActualWidth > 1 ? pill.ActualWidth : 264);
        float h = (float)(pill.ActualHeight > 1 ? pill.ActualHeight : 30);
        visual.CenterPoint = new Vector3(w / 2f, h / 2f, 0);
        visual.Opacity = 0f;
        visual.Scale = new Vector3(0.94f, 0.92f, 1f);
        visual.Properties.InsertVector3("Translation", new Vector3(0, -8f, 0));

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 1f, CreateIosEase(compositor));
        fade.Duration = TimeSpan.FromMilliseconds(150);
        visual.StartAnimation("Opacity", fade);

        visual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.76f, periodMs: 44));
        visual.StartAnimation("Translation", CreateLiquidSpringAnimation(compositor, Vector3.Zero, dampingRatio: 0.76f, periodMs: 44));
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
        visual.Scale = new Vector3(1.055f, 0.96f, 1f);
        visual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.68f, periodMs: 36));
    }

    private static void AnimateDialogIn(FrameworkElement overlay, FrameworkElement card)
    {
        if (!MotionEnabled)
        {
            ResetMotionVisual(overlay);
            ResetMotionVisual(card);
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(card, true);
        var overlayVisual = ElementCompositionPreview.GetElementVisual(overlay);
        var cardVisual = ElementCompositionPreview.GetElementVisual(card);
        var compositor = cardVisual.Compositor;
        var ease = CreateIosEase(compositor);

        float w = (float)(card.ActualWidth > 1 ? card.ActualWidth : 440);
        float h = (float)(card.ActualHeight > 1 ? card.ActualHeight : 240);
        overlayVisual.Opacity = 0f;
        cardVisual.Opacity = 0f;
        cardVisual.Scale = new Vector3(0.985f, 0.985f, 1);
        cardVisual.CenterPoint = new Vector3(w / 2f, h / 2f, 0);
        cardVisual.Properties.InsertVector3("Translation", new Vector3(0, 10f, 0));

        var overlayFade = compositor.CreateScalarKeyFrameAnimation();
        overlayFade.InsertKeyFrame(1f, 1f, ease);
        overlayFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.MicroMs + 20);

        var cardFade = compositor.CreateScalarKeyFrameAnimation();
        cardFade.InsertKeyFrame(1f, 1f, ease);
        cardFade.Duration = TimeSpan.FromMilliseconds(Ios27Motion.NormalMs);

        overlayVisual.StartAnimation("Opacity", overlayFade);
        cardVisual.StartAnimation("Opacity", cardFade);
        cardVisual.StartAnimation("Scale", CreateLiquidSpringAnimation(compositor, Vector3.One, dampingRatio: 0.78f, periodMs: 44));
        cardVisual.StartAnimation("Translation", CreateLiquidSpringAnimation(compositor, Vector3.Zero, dampingRatio: 0.80f, periodMs: 44));
    }

    private static void AnimateDialogOut(FrameworkElement overlay, FrameworkElement card, Action completed)
    {
        AnimateDialogOutPhase(overlay, card, completed);
    }

    private static void AnimateSectionOut(FrameworkElement element)
    {
        // ContentStack is a persistent host. Animating the host itself can leave the next page
        // inheriting a stale compositor opacity/offset when navigation is superseded.
        // Keep page containers deterministic; motion belongs inside transient controls/dialogs.
        if (element.IsLoaded) ResetMotionVisual(element);
    }
}
