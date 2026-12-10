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

    private async Task HydrateGpuDriverCenterAsyncPhase(Task<GpuDriverInfo?> detection, long detectionGeneration, CancellationToken navigationToken, int navigationGeneration)
    {
        GpuDriverInfo? info;
        try { info = await detection.ConfigureAwait(false); }
        catch (Exception ex)
        {
            // A fault must not pin the completed detection forever, preventing
            // retries when the GPU page is visited again.
            _ = System.Threading.Interlocked.CompareExchange(ref _gpuDeferredDetectionTask, null, detection);
            LogService.Error("GPU deferred hydration failed", ex);
            return;
        }
        if (info == null || detectionGeneration != GpuDriverService.DetectionCacheGeneration)
        {
            _ = System.Threading.Interlocked.CompareExchange(ref _gpuDeferredDetectionTask, null, detection);
            return;
        }

        // WinUI-owned GPU state must only be published on its dispatcher,
        // AFTER validating navigation and PnP generations. Previously a
        // cancelled page could overwrite _gpuInfo from a worker thread.
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _ = System.Threading.Interlocked.CompareExchange(ref _gpuDeferredDetectionTask, null, detection);
            if (_windowLifetimeCts.IsCancellationRequested || navigationToken.IsCancellationRequested ||
                navigationGeneration != _navigationGeneration || _section != "gpu" ||
                detectionGeneration != GpuDriverService.DetectionCacheGeneration)
                return;
            _gpuInfo = info;
            ApplyGpuInfoToLiveUi(info);
        }))
            _ = System.Threading.Interlocked.CompareExchange(ref _gpuDeferredDetectionTask, null, detection);
    }
}

