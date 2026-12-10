using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class NativeSystemProbeService
{
    private static readonly string[] WindowsUpdateServiceNames =
        ["wuauserv", "bits", "cryptsvc", "usosvc"];

    private static Dictionary<uint, double?> ReadStorageTemperaturesFresh(int generation)
    {
        Interlocked.Increment(ref _storageTemperatureFreshLoadCount);
        var map = new Dictionary<uint, double?>();
        try
        {
            var disks = RustNativeCore.TryGetPhysicalDiskSnapshot();
            if (disks is null)
                throw new InvalidOperationException("Native disk temperature snapshot unavailable.");
            foreach (var disk in disks)
            {
                if (disk.Temperature is > 0 and < 200)
                    map[disk.Index] = disk.Temperature;
            }
            if (generation == Volatile.Read(ref _storageTemperatureGeneration))
            {
                var samples = new DiskTemperatureSample[map.Count];
                int sampleIndex = 0;
                foreach (var item in map)
                    samples[sampleIndex++] = new DiskTemperatureSample(item.Key, item.Value);
                PersistentHardwareCacheService.WriteMachineStable(
                    PersistentDiskTemperatureKey,
                    samples);
            }
        }
        catch (Exception ex)
        {
            LogService.Error("storage", "Storage temperature probe failed", ex);
        }
        return map;
    }

    internal static async Task RunStorageTemperatureStaleCacheSmokeAsync(CancellationToken token)
    {
        InvalidateStorageCache(preserveStableDriverMetadata: true);
        _ = await Task.Run(() => ReadStorageTemperaturesFresh(Volatile.Read(ref _storageTemperatureGeneration)), token).ConfigureAwait(false);
        var fresh = await Task.Run(ReadStorage, token).ConfigureAwait(false);
        if (fresh.Count == 0)
            throw new InvalidOperationException("Storage temperature stale-cache smoke could not establish a fresh disk snapshot.");

        int freshLoadsBeforePreserve = Volatile.Read(ref _storageTemperatureFreshLoadCount);
        InvalidateStorageCache(preserveStableDriverMetadata: true, invalidateTemperatures: false);
        var preserveSw = System.Diagnostics.Stopwatch.StartNew();
        var preserved = await Task.Run(ReadStorage, token).ConfigureAwait(false);
        long preserveReadMs = preserveSw.ElapsedMilliseconds;
        int freshLoadsAfterPreserve = Volatile.Read(ref _storageTemperatureFreshLoadCount);
        if (preserved.Count != fresh.Count || freshLoadsAfterPreserve != freshLoadsBeforePreserve)
            throw new InvalidOperationException(
                $"Storage temperature preserve invalidation failed. disks={preserved.Count}/{fresh.Count} freshLoads={freshLoadsBeforePreserve}->{freshLoadsAfterPreserve}.");

        if (!PersistentHardwareCacheService.BackdateForSmoke(PersistentDiskTemperatureKey, TimeSpan.FromMinutes(5)))
            throw new InvalidOperationException("Storage temperature stale-cache smoke could not backdate the persistent temperature cache.");

        lock (ProbeCacheLock)
        {
            _storageProbeCache = null;
            _storageProbeAt = default;
        }

        int staleBefore = Volatile.Read(ref _storageTemperatureStaleHitCount);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var staleRead = await Task.Run(ReadStorage, token).ConfigureAwait(false);
        long staleReadMs = sw.ElapsedMilliseconds;
        int staleAfter = Volatile.Read(ref _storageTemperatureStaleHitCount);
        if (staleRead.Count == 0 || staleAfter != staleBefore + 1)
            throw new InvalidOperationException($"Storage temperature stale-cache path was not used. before={staleBefore} after={staleAfter} count={staleRead.Count}.");

        Task? refresh;
        lock (StorageTemperatureRefreshLock) refresh = _storageTemperatureRefreshTask;
        if (refresh != null)
            await refresh.WaitAsync(token).ConfigureAwait(false);

        lock (ProbeCacheLock)
        {
            _storageProbeCache = null;
            _storageProbeAt = default;
        }

        int staleBeforeFreshRead = Volatile.Read(ref _storageTemperatureStaleHitCount);
        var refreshed = await Task.Run(ReadStorage, token).ConfigureAwait(false);
        int staleAfterFreshRead = Volatile.Read(ref _storageTemperatureStaleHitCount);
        if (refreshed.Count == 0 || staleAfterFreshRead != staleBeforeFreshRead)
            throw new InvalidOperationException("Storage temperature background refresh did not restore a fresh persistent cache.");

        LogService.Info("performance",
            $"STORAGE_TEMPERATURE_STALE_CACHE_SMOKE_OK disks={fresh.Count} preserveReadMs={preserveReadMs} staleReadMs={staleReadMs} staleHits={staleAfter - staleBefore}");
    }


    // The error channel probe looks back over at most this many events, and an
    // unreadable or sanitized channel is not the same answer as an empty one.
    // Both engines therefore yield either no verdict (native) or the unknown
    // sentinel (managed) instead of reporting a failure as "no errors", and a
    // probe that stopped at the limit reports it as a limit, not a count.
    internal const int UpdateErrorProbeLimit = 80;
    internal const int UpdateErrorCountUnknown = -1;


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
    }

}
