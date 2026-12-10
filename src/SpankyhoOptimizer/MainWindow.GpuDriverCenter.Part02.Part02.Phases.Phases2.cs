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

    private async Task GpuDeferredRenderPhaseBAsyncPhase(long renderMs, StackPanel initialDriverStatusHost)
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
}

