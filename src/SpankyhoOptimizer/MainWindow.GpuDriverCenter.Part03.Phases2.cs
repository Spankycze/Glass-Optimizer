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

    private void ScheduleGpuStatsShellPhase(StackPanel host, CancellationToken token, int generation)
    {
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (ReferenceEquals(_gpuStatsQueuedHost, host)) _gpuStatsQueuedHost = null;
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "gpu" || !ReferenceEquals(_gpuStatsHost, host) || host.Parent == null || host.Children.Count > 0)
                return;

            var sw = System.Diagnostics.Stopwatch.StartNew();

            // Never reparent a live WinUI visual from a previous GPU page. Under rapid
            // GPU -> other-section navigation CoreMessaging can still own composition
            // state for the detached tree, and native reparenting can fault before a
            // managed exception is observable. Keep the data cached, not the visual.
            var statsShell = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 14) };
            for (int i = 0; i < 3; i++) statsShell.ColumnDefinitions.Add(new ColumnDefinition());
            string name = _gpuInfo?.Name ?? "Detekuji GPU…";
            _gpuNameTile = BuildFeatureTile("gpu", "GPU", name, _gpuInfo?.Vendor ?? "Detekce probíhá");
            _gpuDriverTile = BuildFeatureTile("components", "ZDROJE OVLADAČŮ", "2", "NVIDIA + Exostenza");
            _gpuDriverCenterTile = BuildFeatureTile("system", "OVLADAČE GPU", "PŘIPRAVENO", "Oficiální ovladač + volitelná Exostenza");
            var gpuCards = new[] { _gpuNameTile, _gpuDriverTile, _gpuDriverCenterTile };
            for (int i = 0; i < gpuCards.Length; i++)
            {
                Grid.SetColumn(gpuCards[i], i);
                statsShell.Children.Add(gpuCards[i]);
            }

            _gpuStatsShell = statsShell;
            host.Children.Add(statsShell);
        }))
        {
            if (ReferenceEquals(_gpuStatsQueuedHost, host)) _gpuStatsQueuedHost = null;
        }
    }
}
