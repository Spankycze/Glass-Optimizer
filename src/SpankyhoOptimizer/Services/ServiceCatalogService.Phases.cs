using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class ServiceCatalogService
{

    private static void RunRecommendedStartModesMeasurementsPhase(int runs)
    {
        (ServiceInfo[] Rows, double Ms, long Bytes) MeasureManaged()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var rows = ScanManaged(CancellationToken.None) ??
                throw new InvalidOperationException("Managed service catalog root is unavailable.");
            watch.Stop();
            return (rows, watch.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before);
        }

        (ServiceInfo[] Rows, double Ms, long Bytes) MeasureNative()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var rows = ReadNativeCatalog() ??
                throw new InvalidOperationException("Native service catalog returned no verdict.");
            watch.Stop();
            return (rows, watch.Elapsed.TotalMilliseconds,
                GC.GetAllocatedBytesForCurrentThread() - before);
        }

        var managedMs = new double[runs];
        var nativeMs = new double[runs];
        var targetMs = new double[runs];
        long managedBytes = 0, nativeBytes = 0, targetBytes = 0;
        int rowCount = 0;
        for (int i = 0; i < runs; i++)
        {
            (ServiceInfo[] Rows, double Ms, long Bytes) managed;
            (ServiceInfo[] Rows, double Ms, long Bytes) native;
            if ((i & 1) == 0)
            {
                managed = MeasureManaged();
                native = MeasureNative();
            }
            else
            {
                native = MeasureNative();
                managed = MeasureManaged();
            }
            managedMs[i] = managed.Ms;
            nativeMs[i] = native.Ms;
            managedBytes += managed.Bytes;
            nativeBytes += native.Bytes;
            if (!managed.Rows.SequenceEqual(native.Rows))
                throw new InvalidOperationException("Native service catalog differs from managed scan.");
            rowCount = managed.Rows.Length;

            long before = GC.GetAllocatedBytesForCurrentThread();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var targets = ReadRecommendedStartTypes();
            watch.Stop();
            targetMs[i] = watch.Elapsed.TotalMilliseconds;
            targetBytes += GC.GetAllocatedBytesForCurrentThread() - before;

            foreach (string name in RecommendedTargetNames)
            {
                var fromCatalog = managed.Rows.FirstOrDefault(x =>
                    string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                bool found = targets.TryGetValue(name, out int actual);
                if ((fromCatalog != null) != found ||
                    (found && fromCatalog!.StartType != actual))
                    throw new InvalidOperationException(
                        $"Recommended service {name} does not match full registry scan.");
            }
        }
        Array.Sort(managedMs);
        Array.Sort(nativeMs);
        Array.Sort(targetMs);
        LogService.Info("performance",
            $"SERVICE_CATALOG_NATIVE_SMOKE_OK rows={rowCount} targets={RecommendedTargetNames.Length} " +
            $"runs={runs} managedMedianMs={managedMs[2]:F2} nativeMedianMs={nativeMs[2]:F2} " +
            $"targetedMedianMs={targetMs[2]:F2} managedAllocatedBytesCurrentThread={managedBytes} " +
            $"nativeAllocatedBytesCurrentThread={nativeBytes} " +
            $"targetAllocatedBytesCurrentThread={targetBytes} matching=true readOnly=true");
    }
}

