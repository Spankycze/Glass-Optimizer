using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<(long RenderMs, StackPanel InitialStatsHost, StackPanel InitialDriverStatusHost)> GpuDeferredRenderPhaseAAsync()
    {
        for (int i = 0; i < 40 && (!_mainTabsCompleted || !_deferredWindowSetupCompleted); i++)
            await Task.Delay(25);
        await Task.Delay(50);

        GpuDriverService.InvalidateDetectionCache();
        bool prewarmedIntro = _gpuStaticHero != null && _gpuHeroActionsHost != null;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("gpu");
        if (_gpuDetectionGeneration != GpuDriverService.DetectionCacheGeneration)
            throw new InvalidOperationException("GPU generation invalidation did not reach the UI cache.");
        sw.Stop();
        long renderMs = sw.ElapsedMilliseconds;
        // The stats host itself belongs to the synchronous page snapshot,
        // even though its expensive feature tiles are filled in later.
        // The ordering contract is Intro -> Stats -> Driver status -> Cards.
        if (_gpuStatsHost == null || _gpuDriverStatusHost == null || _gpuDriverCardsHost == null ||
            !ContentStack.Children.Contains(_gpuStatsHost) ||
            !ContentStack.Children.Contains(_gpuDriverStatusHost) ||
            !ContentStack.Children.Contains(_gpuDriverCardsHost) ||
            ContentStack.Children.IndexOf(_gpuStatsHost) >= ContentStack.Children.IndexOf(_gpuDriverStatusHost) ||
            ContentStack.Children.IndexOf(_gpuDriverStatusHost) >= ContentStack.Children.IndexOf(_gpuDriverCardsHost))
            throw new InvalidOperationException("GPU stats/driver-status placeholders were not attached in their original order during foreground navigation.");
        var initialStatsHost = _gpuStatsHost;
        var initialDriverStatusHost = _gpuDriverStatusHost;
        if (prewarmedIntro)
            LogService.Info("performance", "GPU_INTRO_PREWARM_SMOKE_OK");
        else
            LogService.Info("performance", "GPU_INTRO_PREWARM_SMOKE_MISS");
        return (renderMs, initialStatsHost!, initialDriverStatusHost!);
    }

    private async Task GpuDeferredRenderPhaseBAsync(long renderMs, StackPanel initialDriverStatusHost)
    {
        await GpuDeferredRenderPhaseBAsyncPhase(renderMs, initialDriverStatusHost);
    }

    private async Task GpuDeferredRenderPhaseCAsync(StackPanel initialStatsHost, StackPanel initialDriverStatusHost)
    {
        await GpuDeferredRenderPhaseCAsyncPhase(initialStatsHost, initialDriverStatusHost);
    }

    private async Task GpuDeferredRenderPhaseDAsync()
    {
        // Simulate the second deferred card being lost after the first stage.
        for (int i = 0; i < 40 && (_gpuDriverCardsHost?.Children.Count ?? 0) < 2; i++)
            await Task.Delay(25);
        if (_gpuDriverCardsHost?.Children.Count != 2)
            throw new InvalidOperationException("GPU cards were incomplete before partial-recovery smoke.");
        _gpuDriverCardsHost.Children.RemoveAt(1);
        await ShowSectionAsync("overview");
        await ShowSectionAsync("gpu");
        for (int i = 0; i < 40 && (_gpuDriverCardsHost?.Children.Count ?? 0) < 2; i++)
            await Task.Delay(25);
        if (_gpuDriverCardsHost?.Children.Count != 2)
            throw new InvalidOperationException("GPU partial driver cards were not recovered.");
        LogService.Info("performance", "GPU_PARTIAL_CARDS_RECOVERY_SMOKE_OK");

        // Simulate a rejected initial stats-host dispatch: no attached visual
        // and no rendered children when the GPU page is cached on exit.
        for (int i = 0; i < 40 && (_gpuStatsHost?.Children.Count ?? 0) == 0; i++)
            await Task.Delay(25);
        if (_gpuStatsHost == null || _gpuStatsHost.Children.Count == 0)
            throw new InvalidOperationException("GPU stats were missing before recovery smoke.");
        var detachedStatsHost = _gpuStatsHost;
        detachedStatsHost.Children.Clear();
        ContentStack.Children.Remove(detachedStatsHost);
        // Simulate a page snapshot captured during a rejected initial stats
        // callback, not only a missing visual from an otherwise valid cache.
        if (_gpuPageCache == null || !_gpuPageCache.Remove(detachedStatsHost))
            throw new InvalidOperationException("GPU stats recovery smoke expected an initial cached stats root.");
        await ShowSectionAsync("overview");
        await ShowSectionAsync("gpu");
        for (int i = 0; i < 40 && (detachedStatsHost.Children.Count == 0 ||
             !ContentStack.Children.Contains(detachedStatsHost)); i++)
            await Task.Delay(25);
        int statsIndex = ContentStack.Children.IndexOf(detachedStatsHost);
        int heroIndex = _gpuStaticHero == null ? -1 : ContentStack.Children.IndexOf(_gpuStaticHero);
        int driverIndex = _gpuDriverCardsHost == null ? -1 : ContentStack.Children.IndexOf(_gpuDriverCardsHost);
        if (!ReferenceEquals(_gpuStatsHost, detachedStatsHost) ||
            detachedStatsHost.Children.Count == 0 || statsIndex < 0 ||
            heroIndex < 0 || statsIndex != heroIndex + 1 ||
            driverIndex < 0 || statsIndex >= driverIndex ||
            _gpuPageCache == null || !_gpuPageCache.Contains(detachedStatsHost) ||
            _gpuPageCache.IndexOf(detachedStatsHost) != _gpuPageCache.IndexOf(_gpuStaticHero!) + 1)
            throw new InvalidOperationException("GPU omitted stats root was not recovered in its original visual and cached position.");
        LogService.Info("performance", "GPU_DETACHED_STATS_RECOVERY_SMOKE_OK cacheRestored=true orderRestored=true");
    }
}

