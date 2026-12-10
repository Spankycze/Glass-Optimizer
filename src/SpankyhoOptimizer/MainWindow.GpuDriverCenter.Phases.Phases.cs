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

    private StackPanel GpuLiveHeaderPhasePhase(long liveHeaderStartMs, System.Diagnostics.Stopwatch gpuPhase, CancellationToken token, StackPanel root, StackPanel liveHeaderHost, int liveHeaderGeneration)
    {
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                liveHeaderGeneration != _navigationGeneration ||
                _section != "gpu" ||
                liveHeaderHost.Children.Count > 0)
                return;

            var liveHeaderSw = System.Diagnostics.Stopwatch.StartNew();
            string gpuName = _gpuInfo?.Name ?? "Detekuji GPU…";
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };

            _gpuNameText = new TextBlock
            {
                Text = gpuName,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold,
                Foreground = TextPrimaryBrush(),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(_gpuNameText);

            _gpuUpdateBadge = new TextBlock
            {
                Text = "NEZKONTROLOVÁNO",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = InfoBrush(),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(new Border
            {
                Background = AccentSoftBrush(),
                BorderBrush = SectionBorderBrush(),
                BorderThickness = new Thickness(_darkTheme ? 1.1 : 1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Child = _gpuUpdateBadge
            });
            liveHeaderHost.Children.Add(titleRow);

            _gpuDriverStatus = new TextBlock
            {
                Text = _gpuInfo == null ? "Detekce GPU probíhá na pozadí." : "Připraveno.",
                FontSize = 12.5,
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            };
            liveHeaderHost.Children.Add(_gpuDriverStatus);
            LogService.Info("performance",
                $"GPU_LIVE_HEADER_DEFERRED totalMs={liveHeaderSw.ElapsedMilliseconds} detected={_gpuInfo != null}");
        }))
        {
            LogService.Info("performance", "GPU_LIVE_HEADER_DEFERRED queue=false");
        }
        long liveHeaderMs = gpuPhase.ElapsedMilliseconds - liveHeaderStartMs;
        return root;
    }
}
