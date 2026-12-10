using System;
using System.Collections.Generic;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class MemoryStateService
{

    public static async Task<MemoryStateSnapshot> ApplyRecommendedAsyncPhase2(CancellationToken token, MemoryStateSnapshot before, bool compressionChanged, bool pagefileChanged, bool cacheChanged)
    {
        try
        {
            if (!before.CompressionEnabled)
            {
                await WindowsActions.SetMemoryCompressionAsync(true, token).ConfigureAwait(false);
                compressionChanged = true;
            }

            if (before.AutomaticManagedPagefile == false)
            {
                await Task.Run(() => SetAutomaticManagedPagefile(true), token).ConfigureAwait(false);
                pagefileChanged = true;
            }

            if (before.LargeSystemCache != 0)
            {
                await Task.Run(() => SetLargeSystemCache(0), token).ConfigureAwait(false);
                cacheChanged = true;
            }

            Invalidate();
            var after = await ReadAsync(token).ConfigureAwait(false);
            if (!after.CompressionEnabled)
                throw new InvalidOperationException("Memory Compression read-back nepotvrdil ON.");
            if (before.AutomaticManagedPagefile == false && after.AutomaticManagedPagefile != true)
                throw new InvalidOperationException("Pagefile read-back nepotvrdil System managed.");
            if (after.LargeSystemCache != 0)
                throw new InvalidOperationException("LargeSystemCache read-back nepotvrdil hodnotu 0.");

            LogService.Info("memory",
                $"MEMORY_RECOMMENDED_OK compression={after.CompressionEnabled} pagefile={after.AutomaticManagedPagefile} largeSystemCache={after.LargeSystemCache}");
            return after;
        }
        catch
        {
            try
            {
                if (cacheChanged) await Task.Run(() => SetLargeSystemCache(before.LargeSystemCache), CancellationToken.None).ConfigureAwait(false);
                if (pagefileChanged && before.AutomaticManagedPagefile.HasValue)
                    await Task.Run(() => SetAutomaticManagedPagefile(before.AutomaticManagedPagefile.Value), CancellationToken.None).ConfigureAwait(false);
                if (compressionChanged)
                    await WindowsActions.SetMemoryCompressionAsync(before.CompressionEnabled, CancellationToken.None).ConfigureAwait(false);
                Invalidate();
            }
            catch (Exception rollbackEx)
            {
                LogService.Error("memory", "Memory Recommended rollback failed", rollbackEx);
            }
            throw;
        }
    }
}
