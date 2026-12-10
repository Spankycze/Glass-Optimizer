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

    private void StageDeferredTitleBarCaptionColorsPhase(int generation, int stage)
    {
        try
        {
            ApplyTitleBarCaptionColorStage(stage);

            // Four native WinRT property writes per UI turn; the final region
            // update gets a separate turn. Native caption and hero drag were
            // installed before any of these deferred visual-only operations.
            if (DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    if (generation != _deferredTitleBarVisualsGeneration) return;
                    if (stage < 2) StageDeferredTitleBarCaptionColors(generation, stage + 1);
                    else FinishDeferredTitleBarVisuals();
                })) return;

            // A teardown race must never leave only half of the native style
            // installed; complete any remaining color groups if still alive.
            if (!_windowLifetimeCts.IsCancellationRequested &&
                generation == _deferredTitleBarVisualsGeneration)
            {
                for (int remaining = stage + 1; remaining < 3; remaining++)
                    ApplyTitleBarCaptionColorStage(remaining);
                FinishDeferredTitleBarVisuals();
            }
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Deferred titlebar caption colors failed", ex);
        }
    }
}
