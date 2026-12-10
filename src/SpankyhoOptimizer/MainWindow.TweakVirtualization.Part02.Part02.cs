using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void ClearDeferredVirtualGroups(string section)
    {
        if (!_deferredVirtualStates.TryGetValue(section, out var state)) return;
        state.Generation++;
        state.BatchQueued = false;
        state.Groups.Clear();
        state.RowTemplate = null;
    }

    private int GetDeferredVirtualGroupCount(string section) =>
        _deferredVirtualStates.TryGetValue(section, out var state) ? state.Groups.Count : 0;

    // Smoke/QA only: navigation returns after the page root, while virtual
    // groups are attached in bounded dispatcher batches. Wait for the real
    // queue to drain instead of relying on a fixed delay, so layout checks
    // never inspect a half-populated System page.
    internal async Task WaitForDeferredVirtualGroupsAsync(string section, int timeoutMs = 3000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (!_deferredVirtualStates.TryGetValue(section, out var state) ||
                (!state.BatchQueued && state.Groups.Count == 0))
                return;
            await Task.Delay(15);
        }
    }

    // Navigation-only read-only performance regression: the GPU hardware
    // and card shell should not be discarded when tweak detection becomes stale.
    internal async Task RunGpuStaleCacheNavigationSmokeAsync()
    {
        await ShowSectionAsync("gpu");
        for (int i = 0; i < 120 && _gpuPageCache == null; i++)
            await Task.Delay(25);
        if (_gpuPageCache == null || _gpuTweakHost == null)
            throw new InvalidOperationException("GPU stale-cache smoke could not warm complete page.");
        var oldHost = _gpuTweakHost;
        DateTime oldDetectedAt = _tweakCacheTime.TryGetValue("gpu|", out var stamp) ? stamp : default;
        long elapsedMs;
        bool reused;
        try
        {
            _tweakCacheTime["gpu|"] = DateTime.UtcNow.AddSeconds(-95);
            await ShowSectionAsync("settings");
            var stopwatch = Stopwatch.StartNew();
            await ShowSectionAsync("gpu");
            stopwatch.Stop();
            elapsedMs = stopwatch.ElapsedMilliseconds;
            reused = ReferenceEquals(oldHost, _gpuTweakHost);
            if (!reused)
                throw new InvalidOperationException("GPU stale tweak refresh destroyed the cached UI and row viewmodels.");
            for (int i = 0; i < 100 && (!_tweakCacheTime.TryGetValue("gpu|", out var updated) ||
                                              DateTime.UtcNow - updated > TimeSpan.FromSeconds(10)); i++)
                await Task.Delay(25);
            if (!_tweakCacheTime.TryGetValue("gpu|", out var refreshedAt) ||
                DateTime.UtcNow - refreshedAt > TimeSpan.FromSeconds(10))
                throw new InvalidOperationException("GPU stale-cache refresh did not update tweak detection.");
            LogService.Info("performance",
                $"GPU_STALE_CACHE_NAV_SMOKE_OK wallMs={elapsedMs} reusedHost={reused} cards={CountClassicTweakCards(_gpuTweakHost)} backgroundRefresh=true");
        }
        finally
        {
            if (oldDetectedAt != default && _tweakCacheTime.TryGetValue("gpu|", out var now) &&
                now < oldDetectedAt) _tweakCacheTime["gpu|"] = oldDetectedAt;
        }
    }

    internal async Task RunGpuDeferredTweakSmokeAsync()
    {
        InvalidateGpuPageCache(includeStaticShell: true);
        var sw = Stopwatch.StartNew();
        await ShowSectionAsync("gpu");
        long renderMs = sw.ElapsedMilliseconds;
        if (renderMs > 55)
            throw new InvalidOperationException($"GPU foreground render too slow: {renderMs} ms.");

        int expected = _tweaks.Count;
        for (int i = 0; i < 40 && CountClassicTweakCards(_gpuTweakHost) < expected; i++)
            await Task.Delay(25);
        int actual = CountClassicTweakCards(_gpuTweakHost);
        if (expected != 4 || actual != expected)
            throw new InvalidOperationException($"GPU deferred tweak cards incomplete: expected={expected} actual={actual}.");

        for (int i = 0; i < 120 && _gpuPageCache == null; i++)
            await Task.Delay(25);
        if (_gpuPageCache == null)
            throw new InvalidOperationException("GPU page cache was not captured.");

        var host = _gpuTweakHost;
        await ShowSectionAsync("settings");
        await ShowSectionAsync("gpu");
        if (!ReferenceEquals(_gpuTweakHost, host))
            throw new InvalidOperationException("GPU deferred tweak host was rebuilt instead of reattached.");
        if (CountClassicTweakCards(_gpuTweakHost) != expected)
            throw new InvalidOperationException("GPU cached tweak cards were not preserved after reattach.");

        // Also exercise cancellation, navigation ownership and the retry
        // path of the deferred GPU driver status with in-memory fake Tasks.
        await RunGpuDeferredHydrationOwnershipSmokeAsync();
        LogService.Info("performance", $"GPU_DEFERRED_TWEAK_SMOKE_OK renderMs={renderMs} cards={actual} reattached=true hydrationOwnership=true");
    }

    internal async Task RunToggleStateConsistencySmokeAsync()
    {
        var source = CatalogService.GetTweaks("ui").First(x => x.Id == "ui.shortcutarrow");
        await _engine.DetectAsync(new[] { source });
        bool originalPending = source.Pending;

        var vm = new TweakVirtualRowViewModel(source, _tweakViewMode, _ => { }, null!);
        var card = CreateTweakCard(source);
        var attachedHolder = new bool[1];
        try
        {
            await RunToggleStateBodyPhaseAsync(source, vm, card, originalPending, attachedHolder);
        }
        finally
        {
            if (attachedHolder[0])
                ContentStack.Children.Remove(card);
            source.Pending = originalPending;
            vm.Refresh(_tweakViewMode, force: true);
            RefreshClassicTweakCard(card);
        }
        // Global Apply's final readback must preserve a newly staged choice,
        // yet reconcile Pending when Windows really reverted the confirmed
        // value. Exercise the same native-detection path in memory only.
        bool simulatedActual = true;
        var applyReadback = new TweakDefinition
        {
            Id = "smoke.ui.apply-final-readback",
            Section = "smoke",
            Group = "Apply readback",
            Name = "Apply readback",
            Description = "In-memory post-Apply state check",
            RequiresAdmin = false,
            DetectAsync = _ => Task.FromResult(simulatedActual)
        };
        applyReadback.IsLoaded = true;
        applyReadback.Current = true;
        applyReadback.Pending = false; // newer choice after confirmed Apply(true)
        await _engine.DetectAsync(new[] { applyReadback });
        if (!applyReadback.Current || applyReadback.Pending || !applyReadback.IsDirty)
            throw new InvalidOperationException(
                "Post-Apply readback lost the user's newer Pending selection.");

        // No newer edit: real external drift must update BOTH fields so the
        // confirmed target comparison can report failure instead of success.
        applyReadback.Pending = true;
        simulatedActual = false;
        await _engine.DetectAsync(new[] { applyReadback });
        if (applyReadback.Current || applyReadback.Pending || !applyReadback.IsLoaded)
            throw new InvalidOperationException(
                "Post-Apply drift readback did not reconcile the Windows state.");

        LogService.Info("ui", "TOGGLE_STATE_CONSISTENCY_SMOKE_OK virtual=true classic=true visual=true applyPendingPreserved=true driftReconciled=true");
    }

    private void RefreshVirtualTweakRows(bool force = false)
    {
        if (_virtualTweakRows == null) return;
        foreach (var row in _virtualTweakRows) row.Refresh(_tweakViewMode, force);
    }
}
