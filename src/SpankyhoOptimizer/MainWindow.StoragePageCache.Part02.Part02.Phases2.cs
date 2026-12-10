using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunStorageSnapshotResumeSmokeAsyncPhase()
    {
        await ShowSectionAsync("overview");
        InvalidateStoragePageCache();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _storageSnapshotSmokeGate = gate.Task;
        _storageSnapshotSmokeEntered = entered;
        _storageSnapshotSmokeFinished = finished;
        try
        {
            await ShowSectionAsync("storage");
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            var body = _storageSnapshotSmokeBody!;
            var loading = body.Children.Single();
            var shell = _storageSnapshotShellHost;
            CaptureStoragePageCache();
            _storageSnapshotSmokeGate = null;
            _storageSnapshotSmokeEntered = null;
            _storageSnapshotSmokeFinished = null;
            await ShowSectionAsync("overview");
            await ShowSectionAsync("storage");
            for (int i = 0; i < 80 && body.Children.Contains(loading); i++)
                await Task.Delay(25);
            bool ready = !body.Children.Contains(loading) && body.Children.Count > 0 &&
                ReferenceEquals(shell, _storageSnapshotShellHost);
            LogService.Info("performance", $"STORAGE_SNAPSHOT_RESUME_PROBE ready={ready} rows={body.Children.Count} shellPreserved={ReferenceEquals(shell, _storageSnapshotShellHost)}");
            if (!ready)
                throw new InvalidOperationException("Storage DriveInfo data remained loading after cached navigation resumed.");
            var populated = body.Children.ToArray();
            gate.TrySetResult(true);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(4));
            await Task.Delay(50);
            if (!body.Children.SequenceEqual(populated))
                throw new InvalidOperationException("Cancelled snapshot overwrote resumed rows.");
            await ShowSectionAsync("overview");
            await ShowSectionAsync("storage");
            await Task.Delay(100);
            if (!body.Children.SequenceEqual(populated))
                throw new InvalidOperationException("Completed snapshot was rebuilt on cached return.");
            LogService.Info("performance", "STORAGE_SNAPSHOT_RESUME_SMOKE_OK cachedLoading=true staleResultGuard=true completedRowsPreserved=true");
        }
        finally
        {
            _storageSnapshotSmokeGate = null;
            _storageSnapshotSmokeEntered = null;
            _storageSnapshotSmokeFinished = null;
            _storageSnapshotSmokeBody = null;
            gate.TrySetResult(true);
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }
}

