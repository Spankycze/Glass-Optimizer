using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> RunGpuDetectionSmokeAsyncPhase(string[] cli)
    {
            try
            {
                var coldSw = System.Diagnostics.Stopwatch.StartNew();
                var cold = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                if (cold == null) throw new InvalidOperationException("GPU not detected on cold refresh.");
                long coldMs = coldSw.ElapsedMilliseconds;

                var warmSw = System.Diagnostics.Stopwatch.StartNew();
                var warm = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                if (warm == null) throw new InvalidOperationException("GPU not detected on warm refresh.");
                long warmMs = warmSw.ElapsedMilliseconds;

                // Read-only driver-cache invalidation regression: a PnP event
                // must discard BOTH memory and persisted state; a subsequent
                // fresh scan should recreate exactly one current snapshot.
                long oldGeneration = GpuDriverService.DetectionCacheGeneration;
                GpuDriverService.InvalidateDetectionCache();
                if (GpuDriverService.DetectionCacheGeneration != oldGeneration + 1)
                    throw new InvalidOperationException("GPU PnP invalidation generation did not change.");
                var postPnP = await GpuDriverService.TryWarmPersistentDetectionCacheAsync();
                if (postPnP != null)
                    throw new InvalidOperationException("GPU invalidation reused stale persisted GPU information.");
                var refreshed = await GpuDriverService.DetectPrimaryGpuAsync(forceRefresh: true);
                var cached = await GpuDriverService.DetectPrimaryGpuAsync();
                if (refreshed == null || !ReferenceEquals(refreshed, cached))
                    throw new InvalidOperationException("GPU fresh scan was not published as the active cache.");

                LogService.Info($"GPU_DETECTION_SMOKE_OK coldMs={coldMs} warmMs={warmMs} gpu={warm.Name} version={warm.DisplayVersion} pnpGenerationChanged=true staleDiskRejected=true");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("GPU_DETECTION_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
    }
}

