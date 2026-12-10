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
    private void ScheduleGpuStatsShell(StackPanel host, CancellationToken token, int generation)
    {
        if (ReferenceEquals(_gpuStatsQueuedHost, host) || host.Children.Count > 0) return;
        _gpuStatsQueuedHost = host;
        ScheduleGpuStatsShellPhase(host, token, generation);
    }

    private void ScheduleGpuHeroActions(StackPanel host, CancellationToken token)
    {
        if (ReferenceEquals(_gpuHeroActionsQueuedHost, host) || host.Children.Count > 0) return;
        int generation = _navigationGeneration;
        _gpuHeroActionsQueuedHost = host;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ReferenceEquals(_gpuHeroActionsQueuedHost, host)) _gpuHeroActionsQueuedHost = null;
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu" || !ReferenceEquals(_gpuHeroActionsHost, host) || host.Parent == null || host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            host.Children.Add(PrimaryQuickButton("Zkontrolovat ovladače", CheckGpuDriverUpdatesAsync));
            host.Children.Add(QuickButton("Vlastní driver", PickAndInstallDriverAsync));
            host.Children.Add(QuickButton("Cache", () =>
            {
                Directory.CreateDirectory(GpuDriverService.CacheDir);
                ProcessRunner.Open(GpuDriverService.CacheDir);
                return Task.CompletedTask;
            }));
            LogService.Info("performance", $"GPU_HERO_ACTIONS_DEFERRED ms={sw.ElapsedMilliseconds}");
        }))
        {
            if (ReferenceEquals(_gpuHeroActionsQueuedHost, host)) _gpuHeroActionsQueuedHost = null;
        }
    }

    private static async Task<GpuDriverInfo?> ResolveWarmGpuOrDetectAsync(
        Task<GpuDriverInfo?>? persistedRead,
        Func<Task<GpuDriverInfo?>> fallbackDetect,
        CancellationToken cancellationToken,
        Action<Exception> reportCacheFailure)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (persistedRead != null)
        {
            try
            {
                var persisted = await persistedRead.ConfigureAwait(false);
                if (persisted != null) return persisted;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // A failed optional disk cache must not prevent a live GPU
                // detection. Only the fallback failure is terminal.
                reportCacheFailure(ex);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await fallbackDetect().ConfigureAwait(false);
    }

    private async Task<GpuDriverInfo?> ResolveGpuInfoDeferredAsync()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            return await ResolveWarmGpuOrDetectAsync(
                _gpuPersistentWarmTask,
                () => GpuDriverService.DetectPrimaryGpuAsync(_windowLifetimeCts.Token),
                _windowLifetimeCts.Token,
                ex => LogService.Error("GPU persisted warm read failed, trying live detection", ex))
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_windowLifetimeCts.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex)
        {
            LogService.Error("GPU deferred detect failed", ex);
            return null;
        }
        finally
        {
            LogService.Info("performance", $"GPU_DEFERRED_DETECT ms={sw.ElapsedMilliseconds}");
        }
    }

    private async Task HydrateGpuDriverCenterAsync(Task<GpuDriverInfo?> detection, long detectionGeneration, CancellationToken navigationToken, int navigationGeneration)
    {
        await HydrateGpuDriverCenterAsyncPhase(detection, detectionGeneration, navigationToken, navigationGeneration);
    }

    // Test only: fake completed Task values. Never scans hardware, touches
    // the persisted GPU cache, installs drivers, or changes Windows settings.
    internal async Task RunGpuDeferredHydrationOwnershipSmokeAsync()
    {
        await ShowSectionAsync("gpu");
        var originalInfo = _gpuInfo;
        var originalTask = _gpuDeferredDetectionTask;
        long detectionGeneration = GpuDriverService.DetectionCacheGeneration;
        int activeNavigation = _navigationGeneration;
        var staleInfo = new GpuDriverInfo("STALE GPU SMOKE", "Test", "0", "0", null);
        await RunGpuDeferredHydrationOwnershipSmokeAsyncPhase(originalInfo, originalTask, detectionGeneration, activeNavigation, staleInfo);
    }

    private void ApplyGpuInfoToLiveUi(GpuDriverInfo info)
    {
        if (_gpuNameText != null) _gpuNameText.Text = info.Name;
        if (_gpuDriverStatus != null) _gpuDriverStatus.Text = "Připraveno.";
        UpdateGpuFeatureTile(_gpuNameTile, info.Name, info.Vendor);
        UpdateGpuFeatureTile(_gpuDriverTile, "2", "NVIDIA + Exostenza");
        if (_gpuExostenzaCard != null)
            _gpuExostenzaCard.Visibility = GpuDriverService.IsExostenzaCompatible(info) ? Visibility.Visible : Visibility.Collapsed;
        LogService.Info("performance", $"GPU_DEFERRED_UI_APPLIED vendor={info.Vendor} version={info.DisplayVersion}");
    }

    private static void UpdateGpuFeatureTile(Border? tile, string value, string detail)
    {
        if (tile?.Child is not Grid grid || grid.Children.Count < 2 || grid.Children[1] is not StackPanel stack)
            return;
        if (stack.Children.Count > 1 && stack.Children[1] is TextBlock valueText) valueText.Text = value;
        if (stack.Children.Count > 2 && stack.Children[2] is TextBlock detailText) detailText.Text = detail;
    }
}
