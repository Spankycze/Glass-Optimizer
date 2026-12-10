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

    internal async Task RunGpuDeferredHydrationOwnershipSmokeAsyncPhase(GpuDriverInfo? originalInfo, System.Threading.Tasks.Task<GpuDriverInfo?>? originalTask, long detectionGeneration, int activeNavigation, GpuDriverInfo staleInfo)
    {
        try
        {
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            var stale = Task.FromResult<GpuDriverInfo?>(staleInfo);
            _gpuDeferredDetectionTask = stale;
            await HydrateGpuDriverCenterAsync(stale, detectionGeneration, cancelled.Token, activeNavigation);
            await Task.Delay(40);
            if (!ReferenceEquals(_gpuInfo, originalInfo) || _gpuDeferredDetectionTask != null)
                throw new InvalidOperationException("Cancelled GPU hydration mutated the current driver or retained its completed task.");

            var wrongNavigation = Task.FromResult<GpuDriverInfo?>(staleInfo);
            _gpuDeferredDetectionTask = wrongNavigation;
            await HydrateGpuDriverCenterAsync(wrongNavigation, detectionGeneration, CancellationToken.None, activeNavigation - 1);
            await Task.Delay(40);
            if (!ReferenceEquals(_gpuInfo, originalInfo) || _gpuDeferredDetectionTask != null)
                throw new InvalidOperationException("Stale-navigation GPU hydration published a driver or retained its task.");

            var missing = Task.FromResult<GpuDriverInfo?>(null);
            _gpuDeferredDetectionTask = missing;
            await HydrateGpuDriverCenterAsync(missing, detectionGeneration, CancellationToken.None, activeNavigation);
            if (!ReferenceEquals(_gpuInfo, originalInfo) || _gpuDeferredDetectionTask != null)
                throw new InvalidOperationException("Missing GPU result blocked the next detection retry.");

            int fallbackRuns = 0, readFailures = 0;
            Task<GpuDriverInfo?> Probe()
            {
                fallbackRuns++;
                return Task.FromResult<GpuDriverInfo?>(staleInfo);
            }
            var recovered = await ResolveWarmGpuOrDetectAsync(
                Task.FromException<GpuDriverInfo?>(new IOException("synthetic cache failure")),
                Probe, CancellationToken.None, _ => readFailures++);
            if (!ReferenceEquals(recovered, staleInfo) || fallbackRuns != 1 || readFailures != 1)
                throw new InvalidOperationException("Faulted persisted GPU cache blocked live fallback.");

            var cached = await ResolveWarmGpuOrDetectAsync(
                Task.FromResult<GpuDriverInfo?>(staleInfo),
                Probe, CancellationToken.None, _ => readFailures++);
            if (!ReferenceEquals(cached, staleInfo) || fallbackRuns != 1 || readFailures != 1)
                throw new InvalidOperationException("Valid persisted GPU cache unnecessarily triggered fallback.");

            using var cancelledProbe = new CancellationTokenSource();
            cancelledProbe.Cancel();
            try
            {
                _ = await ResolveWarmGpuOrDetectAsync(
                    Task.FromResult<GpuDriverInfo?>(null), Probe,
                    cancelledProbe.Token, _ => readFailures++);
                throw new InvalidOperationException("Cancelled GPU cache resolver unexpectedly continued.");
            }
            catch (OperationCanceledException) when (cancelledProbe.IsCancellationRequested) { }
            if (fallbackRuns != 1)
                throw new InvalidOperationException("Cancelled GPU cache resolver executed hardware fallback.");
            LogService.Info(RunGpuWindowWarmFlightPolicySmoke());
            LogService.Info("GPU_DEFERRED_HYDRATION_OWNERSHIP_SMOKE_OK cancelledIgnored=true navigationIgnored=true retryAfterMiss=true cacheFaultFallback=true cacheHitNoProbe=true canceledProbeIgnored=true driverUnchanged=true");
        }
        finally
        {
            _gpuInfo = originalInfo;
            _gpuDeferredDetectionTask = originalTask;
        }
    }
}
