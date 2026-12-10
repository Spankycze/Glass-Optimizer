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
    private async Task RunStorageSnapshotResumeSmokeAsync()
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

    private async Task RunStorageDeferredResumeSmokeAsync()
    {
        await ShowSectionAsync("overview");
        InvalidateStoragePageCache(includeStaticShell: true);
        await ShowSectionAsync("storage");
        var staticHost = _storageStaticShellHost!;
        var snapshotHost = _storageSnapshotShellHost!;
        var tweakHost = _storageTweakHost!;
        CaptureStoragePageCache();
        for (int i = 0; i < 2; i++)
        {
            await ShowSectionAsync("overview");
            await ShowSectionAsync("storage");
        }
        for (int i = 0; i < 80 &&
            (staticHost.Children.Count != 2 || snapshotHost.Children.Count != 1 ||
             CountClassicTweakCards(tweakHost) != 4 || _storageMaintenanceCard == null); i++)
            await Task.Delay(25);
        bool maintenanceReady = _storageMaintenanceCard != null &&
            ContentStack.Children.Contains(_storageMaintenanceCard);
        bool emptyReady = ReferenceEquals(_storageStaticShellHost, staticHost) &&
            ReferenceEquals(_storageSnapshotShellHost, snapshotHost) &&
            ReferenceEquals(_storageTweakHost, tweakHost) &&
            staticHost.Children.Count == 2 && snapshotHost.Children.Count == 1 &&
            CountClassicTweakCards(tweakHost) == 4 && maintenanceReady;
        string emptyDetail = $"static={staticHost.Children.Count} snapshot={snapshotHost.Children.Count} tweaks={CountClassicTweakCards(tweakHost)} maintenance={maintenanceReady}";
        await ShowSectionAsync("overview");
        await ShowSectionAsync("storage");
        bool maintenanceReattached = _storageMaintenanceCard != null &&
            ContentStack.Children.Contains(_storageMaintenanceCard);

        await ShowSectionAsync("overview");
        InvalidateStoragePageCache(includeStaticShell: true);
        var interrupted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        StackPanel? partialHost = null;
        Border? firstCard = null;
        int cardsAtCancel = 0;
        bool observing = true;
        async Task SupersedePartialAsync()
        {
            try
            {
                await ShowSectionAsync("overview");
                await ShowSectionAsync("storage");
                interrupted.TrySetResult(true);
            }
            catch (Exception ex) { interrupted.TrySetException(ex); }
        }
        void ObservePartial()
        {
            if (!observing) return;
            int count = CountClassicTweakCards(_storageTweakHost);
            if (_section == "storage" && count > 0 && count < 4)
            {
                observing = false;
                partialHost = _storageTweakHost;
                firstCard = partialHost!.Children.OfType<Border>().First(x => x.Child is Grid);
                cardsAtCancel = count;
                CaptureStoragePageCache();
                SafeTaskService.Forget(SupersedePartialAsync(), "storage", "Partial batch resume smoke");
                return;
            }
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ObservePartial))
                interrupted.TrySetException(new InvalidOperationException("Storage partial observer could not enqueue."));
        }
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ObservePartial);
        try
        {
            await ShowSectionAsync("storage");
            await interrupted.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
        finally { observing = false; }
        for (int i = 0; i < 80 && CountClassicTweakCards(partialHost) < 4; i++)
            await Task.Delay(25);
        await Task.Delay(100);
        bool partialReady = partialHost != null && ReferenceEquals(_storageTweakHost, partialHost) &&
            CountClassicTweakCards(partialHost) == 4 && firstCard != null &&
            partialHost.Children.Contains(firstCard) &&
            partialHost.Children.Count == _tweaks.Count + _tweaks.Select(t => t.Group).Distinct().Count();
        LogService.Info("performance",
            $"STORAGE_CONTENT_RESUME_PROBE emptyReady={emptyReady} {emptyDetail} maintenanceReattached={maintenanceReattached} partialReady={partialReady} cardsAtCancel={cardsAtCancel} partialCards={CountClassicTweakCards(partialHost)}");
        if (!emptyReady || !maintenanceReattached || !partialReady)
            throw new InvalidOperationException($"Storage deferred content did not resume: {emptyDetail}; maintenanceReattached={maintenanceReattached}; partialCards={CountClassicTweakCards(partialHost)}.");
        LogService.Info("performance", "STORAGE_CONTENT_RESUME_SMOKE_OK emptyCache=true partialCache=true controlsPreserved=true duplicates=false");
    }

    internal async Task RunStorageStaleCacheNavigationSmokeAsync()
    {
        await ShowSectionAsync("storage");
        for (int i = 0; i < 140 && _storagePageCache == null; i++)
            await Task.Delay(25);
        if (_storagePageCache == null || _storageTweakHost == null)
            throw new InvalidOperationException("Storage cache did not reach a completed page.");
        var existingHost = _storageTweakHost;
        _tweakCacheTime["storage|"] = DateTime.UtcNow.AddSeconds(-95);
        await ShowSectionAsync("settings");
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("storage");
        stopwatch.Stop();
        if (!ReferenceEquals(existingHost, _storageTweakHost))
            throw new InvalidOperationException("Stale storage detection rebuilt cached UI instead of reusing it.");
        for (int i = 0; i < 100 && (!_tweakCacheTime.TryGetValue("storage|", out var refreshed) ||
                                      DateTime.UtcNow - refreshed > TimeSpan.FromSeconds(10)); i++)
            await Task.Delay(25);
        if (!_tweakCacheTime.TryGetValue("storage|", out var updated) ||
            DateTime.UtcNow - updated > TimeSpan.FromSeconds(10))
            throw new InvalidOperationException("Storage cached UI did not refresh stale tweak detection.");
        LogService.Info("performance",
            $"STORAGE_STALE_CACHE_NAV_SMOKE_OK wallMs={stopwatch.ElapsedMilliseconds} reattached=true refresh=true");
    }

    private async Task RunStorageDeferredStateAfterSettleAsync(string cacheKey, TweakDefinition[] tweaks, bool detect, CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(75, token);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "storage") return;
            await BuildStorageDeferredStateAsync(cacheKey, tweaks, detect, token);
        }
        catch (OperationCanceledException) { }
    }

    private async Task BuildStorageDeferredStateAsync(string cacheKey, TweakDefinition[] tweaks, bool detect, CancellationToken token)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        long detectMs = 0, refreshMs = 0, recommendedMs = 0, captureMs = 0;
        try
        {
            DeferredTweakPlan plan = SplitDeferredTweaks(tweaks);
            await DetectDeferredTweaksAsync(cacheKey, plan.Immediate, detect, token);
            detectMs = perf.ElapsedMilliseconds;
            token.ThrowIfCancellationRequested();
            if (_section != "storage") return;

            RefreshCards();
            refreshMs = perf.ElapsedMilliseconds - detectMs;

            long recommendedStart = perf.ElapsedMilliseconds;
            await BuildHardwareRecommendedPanelAsync("storage", tweaks, token);
            recommendedMs = perf.ElapsedMilliseconds - recommendedStart;

            long captureStart = perf.ElapsedMilliseconds;
            if (!token.IsCancellationRequested && _section == "storage") CaptureStoragePageCache();
            captureMs = perf.ElapsedMilliseconds - captureStart;

            QueueLazyTweaks("storage", plan.Lazy, token);

            LogService.Info("performance",
                $"STORAGE_DEFERRED_PHASE detectMs={detectMs} refreshMs={refreshMs} recommendedMs={recommendedMs} captureMs={captureMs} totalMs={perf.ElapsedMilliseconds} detect={detect}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("storage", "Deferred storage state failed", ex); }
    }
}
