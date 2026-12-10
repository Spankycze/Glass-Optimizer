using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow : Window
{

    private async Task<bool> BuildSectionPageTailAsync(string key, CancellationToken token, int generation, Stopwatch navPhase)
    {
        if (key == "ai") { await BuildAiPageAsync(token); return true; }
        if (key == "ai-runtime")
        {
            if (TryAttachAiRuntimePageCache()) return true;
            await BuildAiSystemRuntimePageAsync(token);
            CaptureAiRuntimePageCache();
            return true;
        }
        if (key == "defender") { await BuildDefenderPageAsync(token); return true; }
        if (key == "gpu")
        {
            long gpuStartMs = navPhase.ElapsedMilliseconds;
            const string gpuCacheKey = "gpu|";
            SynchronizeGpuDetectionGeneration();
            bool gpuStale = !_tweakCacheTime.TryGetValue(gpuCacheKey, out var gpuDetectedAt) ||
                DateTime.UtcNow - gpuDetectedAt > TimeSpan.FromSeconds(90);

            if (_tweakCache.TryGetValue(gpuCacheKey, out var cachedGpuTweaks))
                _tweaks = cachedGpuTweaks;
            else
                _tweaks = EmptyComponentTweaks;

            if (TryAttachGpuPageCache(token))
            {
                // Expired tweak detection is independent of the cached GPU page.
                // Keep its WinUI tree, and re-read states in the background.
                if (gpuStale)
                    SafeTaskService.Forget(
                        RunGpuDeferredStateAfterSettleAsync(gpuCacheKey, _tweaks.ToArray(), true, token, generation),
                        "gpu", "Refresh stale GPU tweaks without rebuilding page");
                return true;
            }
            if (gpuStale) InvalidateGpuPageCache();
            long gpuPrepareMs = navPhase.ElapsedMilliseconds;

            BuildGpuDriverCenter(token);
            long gpuBuildMs = navPhase.ElapsedMilliseconds;
            ThrowIfNavigationStale(generation, token);
            ScheduleGpuActions(token);
            SafeTaskService.Forget(
                CompleteGpuTweaksAfterFirstFrameAsync(gpuCacheKey, gpuStale, token, generation),
                "gpu",
                "Deferred GPU catalog + tweak UI");
            long gpuEndMs = navPhase.ElapsedMilliseconds;
            if (gpuEndMs - gpuStartMs >= 15 || gpuEndMs >= 35)
                LogService.Info("performance", $"GPU_NAV_DIAG preludeMs={gpuStartMs} prepareMs={gpuPrepareMs - gpuStartMs} buildMs={gpuBuildMs - gpuPrepareMs} deferredMs={gpuEndMs - gpuBuildMs} totalMs={gpuEndMs} stale={gpuStale}");
            return true;
        }
        return false;
    }
}

