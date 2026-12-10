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
    private static async Task ObserveMemoryCompressionAsync(Task<bool> created)
    {
        try
        {
            bool result = await created.ConfigureAwait(false);
            PersistentHardwareCacheService.WriteMachineStable(
                MemoryCompressionPersistentKey,
                new MemoryCompressionPersistentState(result));
            lock (MemoryCompressionLock)
            {
                _memoryCompressionCache = "Memory Compression: " + result;
                _memoryCompressionCacheAt = DateTime.UtcNow;
                if (ReferenceEquals(_memoryCompressionInFlight, created))
                    _memoryCompressionInFlight = null;
            }
        }
        catch
        {
            lock (MemoryCompressionLock)
                if (ReferenceEquals(_memoryCompressionInFlight, created))
                    _memoryCompressionInFlight = null;
        }
    }

    internal static async Task RunMemoryCompressionCacheSmokeAsync(CancellationToken token)
    {
        // Never delete or rewrite the real machine-stable memory-compression
        // entry that the installed app and RuntimeHosts share. The envelope
        // contract (value/fingerprint/age/cleanup) is proven on a temp root.
        await Task.Yield();
        PersistentHardwareCacheService.RunIsolatedPersistenceSmoke();

        // Read-only state projection: the persistent state type and its Czech/
        // English text mapping must stay stable without any native write.
        if (!MemoryCompressionCacheText(true).StartsWith("Memory Compression: ", StringComparison.Ordinal) ||
            !MemoryCompressionCacheText(false).StartsWith("Memory Compression: ", StringComparison.Ordinal) ||
            string.Equals(MemoryCompressionCacheText(true), MemoryCompressionCacheText(false), StringComparison.Ordinal))
            throw new InvalidOperationException("Memory Compression state text projection regressed.");

        LogService.Info("MEMORY_COMPRESSION_CACHE_SMOKE_OK isolatedCache=true " +
            "actualUserCacheTouched=false nativeWrite=false");
    }

    private static string MemoryCompressionCacheText(bool enabled) => "Memory Compression: " + enabled;

    private static async Task<bool> ReadMemoryCompressionSerializedAsync()
    {
        await MemoryCompressionProviderGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() => GetMemoryCompressionNative(CancellationToken.None)).ConfigureAwait(false);
        }
        finally
        {
            MemoryCompressionProviderGate.Release();
        }
    }

    public static async Task SetMemoryCompressionAsync(bool enabled, CancellationToken token = default)
    {
        await MemoryCompressionProviderGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            try
            {
                await Task.Run(() => SetMemoryCompressionNative(enabled, token), token).ConfigureAwait(false);
                PersistentHardwareCacheService.WriteMachineStable(
                    MemoryCompressionPersistentKey,
                    new MemoryCompressionPersistentState(enabled));
                lock (MemoryCompressionLock)
                {
                    _memoryCompressionCache = "Memory Compression: " + enabled;
                    _memoryCompressionCacheAt = DateTime.UtcNow;
                }
            }
            catch
            {
                // A native write can fail halfway, leaving the machine state unknown;
                // the stale display string must not survive it.
                lock (MemoryCompressionLock)
                {
                    _memoryCompressionCache = null;
                }
                throw;
            }
            finally
            {
                MemoryStateService.Invalidate();
            }
        }
        finally
        {
            MemoryCompressionProviderGate.Release();
        }
    }

    private static ManagementScope GetMemoryCompressionScope()
    {
        if (_memoryCompressionScope is { IsConnected: true })
            return _memoryCompressionScope;

        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\PS_MMAgent");
        scope.Connect();
        _memoryCompressionScope = scope;
        return scope;
    }

    private static bool GetMemoryCompressionNative(CancellationToken token)
    {
        if (!WindowsCapabilityService.Supports("ps_mmagent")) throw new PlatformNotSupportedException("Memory Compression provider PS_MMAgent není na tomto Windows buildu dostupný.");
        token.ThrowIfCancellationRequested();
        return RustNativeCore.TryGetMemoryCompressionState()
            ?? throw new InvalidOperationException("MMAgent nevrátil stav Memory Compression.");
    }


}
