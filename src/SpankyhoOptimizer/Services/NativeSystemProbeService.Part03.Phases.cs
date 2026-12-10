using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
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

    private static (bool Handled, IReadOnlyList<NativeDiskProbe> Value, List<NativeDiskProbe> ResultList, Dictionary<string, (string Provider, string Version)> Drivers, Dictionary<uint, double?> Temperatures, bool? Trim, List<(uint Index, string Name, string Media, string Bus, string Status, double SizeGb, string Firmware, string Pnp)> Disks) ReadStorageCachePhase()
    {
        lock (ProbeCacheLock)
            if (_storageProbeCache != null && DateTime.UtcNow - _storageProbeAt < TimeSpan.FromSeconds(60)) return (true, _storageProbeCache, null!, null!, null!, null, null!);
        var result = new List<NativeDiskProbe>();
        var phase = System.Diagnostics.Stopwatch.StartNew();

        Dictionary<string, (string Provider, string Version)> drivers = null!;
        Dictionary<uint, double?> temperatures = new();
        bool? trim = null;
        var disks = new List<(uint Index, string Name, string Media, string Bus, string Status, double SizeGb, string Firmware, string Pnp)>();
        long driverMs = 0;
        long temperatureMs = 0;
        long trimMs = 0;
        long diskMs = 0;

        Parallel.Invoke(
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                drivers = ReadDiskDrivers();
                driverMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                foreach (var sample in ReadStorageTemperatures())
                    temperatures[sample.Key] = sample.Value;
                temperatureMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                trim = ReadTrimState();
                trimMs = sw.ElapsedMilliseconds;
            },
            () =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var native = RustNativeCore.TryGetPhysicalDiskSnapshot();
                    if (native is null)
                        throw new InvalidOperationException("Native physical disk snapshot unavailable.");
                    foreach (var x in native)
                    {
                        string name = x.Model;
                        string pnp = x.Pnp;
                        string bus = x.Bus;
                        string media = bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase)
                            ? "SSD"
                            : "Disk";
                        string status = x.Status;
                        disks.Add((
                            x.Index,
                            name,
                            media,
                            bus,
                            status,
                            x.SizeBytes / 1024d / 1024d / 1024d,
                            x.Firmware,
                            pnp));
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("Native storage disk inventory failed", ex);
                }
                diskMs = sw.ElapsedMilliseconds;
            });
        return (false, result, result, drivers, temperatures, trim, disks);
    }

    private static IReadOnlyList<NativeDiskProbe> ReadStorageMergePhase(List<NativeDiskProbe> result, Dictionary<string, (string Provider, string Version)> drivers, Dictionary<uint, double?> temperatures, bool? trim, List<(uint Index, string Name, string Media, string Bus, string Status, double SizeGb, string Firmware, string Pnp)> disks)
    {
        var phase = System.Diagnostics.Stopwatch.StartNew();
        long prepWallMs = phase.ElapsedMilliseconds;
        long mergeStartMs = phase.ElapsedMilliseconds;
        foreach (var disk in disks)
        {
            var driver = drivers.TryGetValue(disk.Pnp, out var exactDriver)
                ? exactDriver
                : (Provider: string.Empty, Version: string.Empty);
            double? temperature = temperatures.TryGetValue(disk.Index, out var mappedTemperature)
                ? mappedTemperature
                : null;
            if (temperature <= 0) temperature = null;
            result.Add(new NativeDiskProbe(
                disk.Name,
                disk.Media,
                disk.Bus,
                disk.Status == "OK" ? "Healthy" : disk.Status,
                disk.Status,
                disk.SizeGb,
                0,
                driver.Provider,
                driver.Version,
                disk.Firmware,
                temperature,
                trim));
        }
        long mergeMs = phase.ElapsedMilliseconds - mergeStartMs;
        var committed = result.ToArray();
        // Return the local, not the field: an invalidation landing between the
        // lock release and a field re-read would hand null out of a
        // non-nullable ReadStorage and the storage page dereferences it.
        lock (ProbeCacheLock) { _storageProbeCache = committed; _storageProbeAt = DateTime.UtcNow; }
        return committed;
    }
}

