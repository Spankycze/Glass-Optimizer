using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadStorageSnapshotAsyncPhase(StackPanel host, CancellationToken token, int generation)
    {
        var smokeGate = _storageSnapshotSmokeGate;
        var smokeEntered = _storageSnapshotSmokeEntered;
        var smokeFinished = _storageSnapshotSmokeFinished;
        if (smokeGate != null) _storageSnapshotSmokeBody = host;
        try
        {
            var rows = await Task.Run(() => (RustNativeCore.TryGetFixedVolumeMetadata() ??
                Array.Empty<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>())
                .Select(static volume =>
                    $"{volume.Name}  •  {volume.FileSystem}  •  {volume.Label}\nVolno {volume.AvailableBytes / 1073741824} GB z {volume.TotalBytes / 1073741824} GB")
                .ToArray(), token).ConfigureAwait(false);
            if (smokeGate != null)
            {
                smokeEntered!.TrySetResult(true);
                await smokeGate.ConfigureAwait(false);
            }
            if (token.IsCancellationRequested || _section != "storage") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "storage" || !ReferenceEquals(_storageSnapshotBody, host)) return;
                var commit = System.Diagnostics.Stopwatch.StartNew();
                host.Children.Clear();
                if (rows.Length == 0)
                    host.Children.Add(new TextBlock { Text = "Nebyl nalezen žádný připravený svazek.", Foreground = TextSecondaryBrush() });
                else
                    foreach (string row in rows) host.Children.Add(new TextBlock { Text = row, FontSize = 12 });
                _storageSnapshotReady = true;
                SchedulePageScrollPolicyRefresh();
                LogService.Info("performance", $"STORAGE_SNAPSHOT_DATA_READY rows={rows.Length} commitMs={commit.ElapsedMilliseconds} generation={generation}");
            });
        }
        // Navigating away cancels this snapshot; that is expected control flow,
        // not a storage failure, and must not be logged as an error.
        catch (OperationCanceledException) when (token.IsCancellationRequested || _windowLifetimeCts.IsCancellationRequested) { }
        catch (Exception ex) { LogService.Error("storage", "DriveInfo snapshot failed", ex); }
        finally
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_storageSnapshotLoadGeneration == generation && ReferenceEquals(_storageSnapshotBody, host))
                    _storageSnapshotLoadGeneration = 0;
            });
            smokeFinished?.TrySetResult(true);
        }
    }
}

