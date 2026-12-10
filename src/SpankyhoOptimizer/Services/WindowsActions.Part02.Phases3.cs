using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsActions
{

    internal static async Task<string> GetMemoryCompressionForUiAsyncPhase(CancellationToken token)
    {
        if (PersistentHardwareCacheService.TryReadMachineStable<MemoryCompressionPersistentState>(
                MemoryCompressionPersistentKey, MemoryCompressionUiStaleTtl, out var persisted, out var persistedAge) &&
            persisted != null)
        {
            string text = "Memory Compression: " + persisted.Enabled;
            lock (MemoryCompressionLock)
            {
                _memoryCompressionCache = text;
                _memoryCompressionCacheAt = DateTime.UtcNow - persistedAge;
                if (persistedAge >= MemoryCompressionCacheTtl)
                    QueueMemoryCompressionRefreshLocked();
            }
            LogService.Info("performance", $"MEMORY_COMPRESSION_UI_PERSISTENT_HIT ageMs={persistedAge.TotalMilliseconds:0}");
            return text;
        }

        return await GetMemoryCompressionAsync(token).ConfigureAwait(false);
    }
}
