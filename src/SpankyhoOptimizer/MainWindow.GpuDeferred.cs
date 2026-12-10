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
    private void ScheduleGpuTweakCards(CancellationToken token)
    {
        var host = _gpuTweakHost;
        if (host == null || ReferenceEquals(_gpuTweakQueuedHost, host) || host.Children.Count > 0) return;
        int generation = _navigationGeneration;
        _gpuTweakQueuedHost = host;

        var groups = new List<(string Name, List<TweakDefinition> Tweaks)>();
        var groupIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in _tweaks)
        {
            if (!groupIndexes.TryGetValue(tweak.Group, out int index))
            {
                index = groups.Count;
                groupIndexes[tweak.Group] = index;
                groups.Add((tweak.Group, new List<TweakDefinition>()));
            }
            groups[index].Tweaks.Add(tweak);
        }
        int groupIndex = 0;
        int tweakIndex = -1;
        double totalUiMs = 0;
        int slices = 0;

        ScheduleGpuTweakCardsPhase(token, host, generation, groups, groupIndex, tweakIndex, totalUiMs, slices);
    }

    private async Task CompleteGpuTweaksAfterFirstFrameAsync(string cacheKey, bool staleDetection, CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(35, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu") return;

            List<TweakDefinition> tweaks;
            if (!_tweakCache.TryGetValue(cacheKey, out tweaks!))
            {
                tweaks = await Task.Run(() => CatalogService.GetTweaks("gpu"), token).ConfigureAwait(false);
                _tweakCache[cacheKey] = tweaks;
            }

            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu") return;
            TweakDefinition[] snapshot = tweaks.ToArray();

            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu") return;

                _tweaks = tweaks;
                _gpuTweakHost = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
                ContentStack.Children.Add(_gpuTweakHost);
                ScheduleGpuTweakCards(token);

                SafeTaskService.Forget(
                    RunGpuDeferredStateAfterSettleAsync(cacheKey, snapshot, staleDetection, token, generation),
                    "gpu",
                    "Deferred GPU state");
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("gpu", "Deferred GPU catalog load failed", ex);
        }
    }

    private async Task RunGpuDeferredStateAfterSettleAsync(string cacheKey, TweakDefinition[] tweaks, bool detect, CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(75, token);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu") return;
            await BuildGpuDeferredStateAsync(cacheKey, tweaks, detect, token);
        }
        catch (OperationCanceledException) { }
    }

    private async Task BuildGpuDeferredStateAsync(string cacheKey, TweakDefinition[] tweaks, bool detect, CancellationToken token)
    {
        try
        {
            DeferredTweakPlan plan = SplitDeferredTweaks(tweaks);
            await DetectDeferredTweaksAsync(cacheKey, plan.Immediate, detect, token);
            token.ThrowIfCancellationRequested();
            if (_section != "gpu") return;
            RefreshCards();
            await BuildHardwareRecommendedPanelAsync("gpu", tweaks, token);
            CaptureGpuPageCache();
            QueueLazyTweaks("gpu", plan.Lazy, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("gpu", "Deferred GPU state failed", ex); }
    }
}