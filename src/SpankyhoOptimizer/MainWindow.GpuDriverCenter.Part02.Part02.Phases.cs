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
        for (int i = 0; i < 40 && _gpuNameText == null; i++)
            await Task.Delay(25);
        if (_gpuNameText == null)
            throw new InvalidOperationException("GPU deferred smoke did not render the deferred live header.");

        for (int i = 0; i < 40 && (initialDriverStatusHost.Children.Count == 0); i++)
            await Task.Delay(25);
        if (initialDriverStatusHost.Children.Count != 1 ||
            initialDriverStatusHost.Children[0] is not Border)
            throw new InvalidOperationException("GPU deferred Driver status surface did not materialize.");

        for (int i = 0; i < 40 &&
            (_gpuNameTile == null || _gpuDriverTile == null || _gpuDriverCenterTile == null ||
             _gpuHeroActionsHost == null || _gpuHeroActionsHost.Children.Count < 3); i++)
            await Task.Delay(25);

        if (_gpuNameTile == null || _gpuDriverTile == null || _gpuDriverCenterTile == null ||
            _gpuHeroActionsHost == null || _gpuHeroActionsHost.Children.Count < 3)
            throw new InvalidOperationException("GPU deferred smoke did not materialize deferred stats/actions.");

        // GPU tweak catalog is intentionally loaded after first paint.
        for (int i = 0; i < 80 && _tweaks.Count != 4; i++)
            await Task.Delay(25);

        if (_tweaks.Count != 4)
            throw new InvalidOperationException($"GPU tweak catalog mismatch tweaks={_tweaks.Count}.");
        if (renderMs > 55)
            throw new InvalidOperationException($"GPU deferred shell render too slow: {renderMs} ms.");

        for (int i = 0; i < 40 && CountClassicTweakCards(_gpuTweakHost) < _tweaks.Count; i++)
            await Task.Delay(25);
        int renderedTweaks = CountClassicTweakCards(_gpuTweakHost);
        if (renderedTweaks != _tweaks.Count)
            throw new InvalidOperationException($"GPU deferred tweak cards incomplete: expected={_tweaks.Count} actual={renderedTweaks}.");

        DateTime deadline = DateTime.UtcNow.AddSeconds(4);
        while (_gpuInfo == null && DateTime.UtcNow < deadline)
            await Task.Delay(25);

        if (_gpuInfo == null)
            throw new InvalidOperationException("GPU deferred smoke did not finish hardware detection.");
        await Task.Delay(50);

        if (!string.Equals(_gpuNameText.Text, _gpuInfo.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("GPU deferred smoke did not hydrate live UI.");

        bool exostenzaVisible = _gpuExostenzaCard?.Visibility == Visibility.Visible;
        if (exostenzaVisible != GpuDriverService.IsExostenzaCompatible(_gpuInfo))
            throw new InvalidOperationException("GPU deferred smoke has stale Exostenza visibility.");

        LogService.Info("performance", $"GPU_DEFERRED_RENDER_SMOKE_OK renderMs={renderMs} gpu={_gpuInfo.Name} version={_gpuInfo.DisplayVersion}");
    }

    private async Task GpuDeferredRenderPhaseCAsync(StackPanel initialStatsHost, StackPanel initialDriverStatusHost)
    {
        // Cache is captured only after deferred tweak detection and the
        // hardware recommendations have finished. A quick return before that
        // is legitimately a new page, not a cached reattachment. Wait for
        // a real snapshot before asserting stable host identity.
        for (int i = 0; i < 120 && _gpuPageCache == null; i++)
            await Task.Delay(25);
        if (_gpuPageCache == null || !_gpuPageCache.Contains(initialStatsHost) ||
            !_gpuPageCache.Contains(initialDriverStatusHost) ||
            _gpuPageCache.IndexOf(initialStatsHost) >= _gpuPageCache.IndexOf(initialDriverStatusHost) ||
            _gpuPageCache.IndexOf(initialDriverStatusHost) >= _gpuPageCache.IndexOf(_gpuDriverCardsHost!))
            throw new InvalidOperationException("GPU snapshot omitted or reordered the deferred Driver status slot.");

        // Regression: GPU's small number of deep native roots must use
        // deferred host cleanup, not 61ms synchronous Children.Clear().
        // Cached stats/cards still must reattach correctly after the swap.
        var gpuHostBeforeExit = ContentStack;
        int gpuCompactClearBefore = _inPlaceNavigationClears;
        await ShowSectionAsync("overview");
        if (ReferenceEquals(ContentStack, gpuHostBeforeExit) ||
            _inPlaceNavigationClears != gpuCompactClearBefore)
            throw new InvalidOperationException("GPU exit synchronously cleared its deep native page instead of swapping hosts.");
        await ShowSectionAsync("gpu");
        for (int i = 0; i < 40 && (_gpuNameText == null || _gpuNameText.Text != _gpuInfo.Name); i++)
            await Task.Delay(25);
        if (_gpuNameText == null || !string.Equals(_gpuNameText.Text, _gpuInfo.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("GPU fast-return navigation left stale detected-device header.");
        if (!ReferenceEquals(_gpuStatsHost, initialStatsHost) ||
            !ReferenceEquals(_gpuDriverStatusHost, initialDriverStatusHost) ||
            initialDriverStatusHost.Children.Count != 1 ||
            _gpuPageCache == null || !_gpuPageCache.Contains(initialStatsHost) ||
            !_gpuPageCache.Contains(initialDriverStatusHost) ||
            !ContentStack.Children.Contains(initialStatsHost) ||
            !ContentStack.Children.Contains(initialDriverStatusHost) ||
            ContentStack.Children.IndexOf(initialStatsHost) >= ContentStack.Children.IndexOf(initialDriverStatusHost) ||
            ContentStack.Children.IndexOf(initialDriverStatusHost) >= ContentStack.Children.IndexOf(_gpuDriverCardsHost))
            throw new InvalidOperationException("GPU cached stats/Driver status hosts were omitted, reordered or recreated after quick return.");
        LogService.Info("performance", "GPU_FAST_RETURN_SMOKE_OK sections=gpu,overview,gpu statsHostCached=true ordered=true");

        // Force a superseded GPU navigation and check that Overview wins.
        await ShowSectionAsync("overview");
        Task pendingGpu = ShowSectionAsync("gpu");
        Task winningOverview = ShowSectionAsync("overview");
        await Task.WhenAll(pendingGpu, winningOverview);
        if (_section != "overview")
            throw new InvalidOperationException("Superseded GPU navigation replaced Overview.");
        await ShowSectionAsync("gpu");
        for (int i = 0; i < 40 && (_gpuNameText == null || _gpuNameText.Text != _gpuInfo.Name); i++)
            await Task.Delay(25);
        if (_gpuNameText == null || _gpuNameText.Text != _gpuInfo.Name)
            throw new InvalidOperationException("GPU navigation cancellation corrupted device header.");
        LogService.Info("performance", "GPU_CANCEL_NAV_SMOKE_OK");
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

