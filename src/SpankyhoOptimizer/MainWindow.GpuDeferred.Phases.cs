using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ScheduleGpuTweakCardsPhase(CancellationToken token, StackPanel? host, int generation, System.Collections.Generic.List<(string Name, System.Collections.Generic.List<TweakDefinition> Tweaks)> groups, int groupIndex, int tweakIndex, double totalUiMs, int slices)
    {
        void QueueNext()
        {
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "gpu" ||
                    !ReferenceEquals(_gpuTweakHost, host))
                {
                    if (ReferenceEquals(_gpuTweakQueuedHost, host)) _gpuTweakQueuedHost = null;
                    return;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                int processed = 0;
                // Do several cheap cards in one UI dispatch, but yield after
                // ~3 ms (or 6 elements) rather than monopolizing a frame.
                while (groupIndex < groups.Count && processed < 6 &&
                       (processed == 0 || sw.Elapsed.TotalMilliseconds < 3))
                {
                    var group = groups[groupIndex];
                    if (tweakIndex < 0)
                    {
                        host.Children.Add(CreateClassicTweakGroupHeader(group.Name, group.Tweaks.Count));
                        tweakIndex = 0;
                    }
                    else
                    {
                        host.Children.Add(CreateClassicTweakCard(group.Tweaks[tweakIndex++]));
                        if (tweakIndex >= group.Tweaks.Count)
                        {
                            groupIndex++;
                            tweakIndex = -1;
                        }
                    }
                    processed++;
                }
                slices++;
                totalUiMs += sw.Elapsed.TotalMilliseconds;
                if (groupIndex < groups.Count)
                    QueueNext();
                else
                {
                    if (ReferenceEquals(_gpuTweakQueuedHost, host)) _gpuTweakQueuedHost = null;
                    LogService.Info("performance",
                        $"GPU_TWEAKS_DEFERRED staged=true uiMs={totalUiMs:F2} slices={slices} count={CountClassicTweakCards(host)}");
                }
            }))
            {
                if (ReferenceEquals(_gpuTweakQueuedHost, host)) _gpuTweakQueuedHost = null;
            }
        }

        QueueNext();
    }
}
