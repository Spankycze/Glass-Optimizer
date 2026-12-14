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

    private static void AnimateDialogOutPhase(FrameworkElement overlay, FrameworkElement card, Action completed)
    {
        if (!MotionEnabled || !overlay.IsLoaded)
        {
            completed();
            return;
        }

        ElementCompositionPreview.SetIsTranslationEnabled(card, true);
        var overlayVisual = ElementCompositionPreview.GetElementVisual(overlay);
        var cardVisual = ElementCompositionPreview.GetElementVisual(card);
        var compositor = cardVisual.Compositor;
        var ease = CreateIosEase(compositor);
        float w = (float)(card.ActualWidth > 1 ? card.ActualWidth : 440);
        float h = (float)(card.ActualHeight > 1 ? card.ActualHeight : 240);
        cardVisual.CenterPoint = new Vector3(w / 2f, h / 2f, 0);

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
            scale.InsertKeyFrame(1f, new Vector3(0.985f, 0.985f, 1), ease);
            scale.Duration = TimeSpan.FromMilliseconds(Ios27Motion.PopupExitMs);
            cardVisual.StartAnimation("Scale", scale);

            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(1f, new Vector3(0, 6f, 0), ease);
            slide.Duration = TimeSpan.FromMilliseconds(Ios27Motion.PopupExitMs);
            cardVisual.StartAnimation("Translation", slide);

            batch.End();
        }
        catch
        {
            batch.Dispose();
            completed();
        }
    }
}

