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
}

