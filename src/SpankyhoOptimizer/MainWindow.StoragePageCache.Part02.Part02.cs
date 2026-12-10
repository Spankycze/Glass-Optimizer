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
        await RunStorageSnapshotResumeSmokeAsyncPhase();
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
        await RunStorageDeferredResumeTailPhaseAsync(emptyReady, emptyDetail);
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
