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

    public static async Task<string> GetMemoryCompressionAsyncPhase(CancellationToken token)
    {
        Task<bool> work;
        lock (MemoryCompressionLock)
        {
            if (_memoryCompressionCache != null && DateTime.UtcNow - _memoryCompressionCacheAt < MemoryCompressionCacheTtl)
                return _memoryCompressionCache;

            if (_memoryCompressionInFlight == null)
            {
                var created = ReadMemoryCompressionSerializedAsync();
                _memoryCompressionInFlight = created;
                work = created;
                _ = ObserveMemoryCompressionAsync(created);
            }
            else
            {
                work = _memoryCompressionInFlight;
            }
        }

        bool enabled = await work.WaitAsync(token).ConfigureAwait(false);
        return "Memory Compression: " + enabled;
    }
}
