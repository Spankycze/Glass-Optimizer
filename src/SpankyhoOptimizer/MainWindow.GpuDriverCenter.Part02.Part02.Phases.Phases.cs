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

    private async Task GpuDeferredRenderPhaseCAsyncPhase(StackPanel initialStatsHost, StackPanel initialDriverStatusHost)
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
}

