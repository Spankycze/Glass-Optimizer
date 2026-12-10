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
    private GpuDriverInfo? _gpuInfo;
    private DriverReleaseInfo? _gpuOfficialRelease;
    private DriverReleaseInfo? _gpuExostenzaRelease;
    private string? _gpuDownloadedPackage;
    private TextBlock? _gpuNameText;
    private TextBlock? _gpuInstalledText;
    private TextBlock? _gpuOfficialText;
    private TextBlock? _gpuCommunityText;
    private TextBlock? _gpuDriverStatus;
    private TextBlock? _gpuUpdateBadge;
    private Border? _gpuNameTile;
    private Border? _gpuDriverTile;
    private Border? _gpuExostenzaCard;
    private Task<GpuDriverInfo?>? _gpuDeferredDetectionTask;
    private void BuildGpuDriverCenter(CancellationToken token = default)
    {
        var (gpuPhase, deferredDetection, detectionGeneration, detectMs, liveHeaderStartMs) = GpuDetectPhase(token);
        var root = GpuLiveHeaderPhase(deferredDetection, detectionGeneration, liveHeaderStartMs, gpuPhase, token);
        var (actionQueueMs, heroCreateMs, actionsMs, heroMs, statsMs, statusMs) = GpuHeroStatsPhase(root, gpuPhase, token);
        GpuCardsPhase(gpuPhase, detectMs, token, actionQueueMs, heroCreateMs, actionsMs, heroMs, statsMs, statusMs, deferredDetection, detectionGeneration);
    }

    private void ScheduleGpuDriverStatusSurface(StackPanel host, StackPanel body, CancellationToken token, int generation)
    {
        if (ReferenceEquals(_gpuDriverStatusQueuedHost, host) || host.Children.Count > 0) return;
        _gpuDriverStatusQueuedHost = host;
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ReferenceEquals(_gpuDriverStatusQueuedHost, host))
                _gpuDriverStatusQueuedHost = null;
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "gpu" || !ReferenceEquals(_gpuDriverStatusHost, host) ||
                !ReferenceEquals(_gpuDriverStatusBody, body) || host.Parent == null ||
                host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            host.Children.Add(BuildSectionSurface(
                "gpu", "Driver status", "Kontrola, stažení a instalace grafických ovladačů", body));
            LogService.Info("performance", $"GPU_STATUS_SURFACE_DEFERRED ms={sw.ElapsedMilliseconds}");
        }))
        {
            if (ReferenceEquals(_gpuDriverStatusQueuedHost, host))
                _gpuDriverStatusQueuedHost = null;
        }
    }


}
