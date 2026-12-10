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

    internal async Task RunGpuStaleCacheNavigationSmokeAsyncPhase()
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
}

