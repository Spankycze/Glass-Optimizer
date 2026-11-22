using System;
using System.Collections.Generic;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal readonly record struct BackgroundProcessStats(int Count, long WorkingSetBytes, double CpuSeconds);

// Query the Windows process table once for the complete Background Activity page.
// The old implementation enumerated the entire table for each of 16 process names.
internal static class BackgroundProcessSnapshotService
{
    // AI only needs presence/absence; never fetch expensive native
    // WorkingSet/TotalProcessorTime when rendering is not involved.
    internal static bool ShouldReadResourceCounters(bool includeDormant) =>
        !includeDormant;

    internal static Dictionary<string, BackgroundProcessStats> Capture(
        IReadOnlyCollection<string> names, CancellationToken token,
        bool readResourceCounters = true)
    {
        // The Background Activity page passes an immutable, prebuilt name set.
        // Reuse it instead of rehashing every name on each refresh.
        IReadOnlySet<string> wanted = PrepareNames(names);
        token.ThrowIfCancellationRequested();
        if (wanted.Count == 0)
            return new Dictionary<string, BackgroundProcessStats>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>? native =
            RustNativeCore.TryGetNamedProcessAggregate(wanted, readResourceCounters);
        if (native != null)
        {
            var nativeMetrics = new Dictionary<string, BackgroundProcessStats>(wanted.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var process in native)
            {
                token.ThrowIfCancellationRequested();
                nativeMetrics[process.Name] = new BackgroundProcessStats(
                    process.Count, readResourceCounters ? process.WorkingSetBytes : 0,
                    readResourceCounters ? process.CpuSeconds : 0);
            }
            return nativeMetrics;
        }
        token.ThrowIfCancellationRequested();
        throw new InvalidOperationException(
            "NativeCore process aggregate is unavailable; background activity inventory failed closed.");
    }

    internal static IReadOnlySet<string> PrepareNames(IReadOnlyCollection<string> names) =>
        names is HashSet<string> ready && ReferenceEquals(ready.Comparer, StringComparer.OrdinalIgnoreCase)
            ? ready
            : new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

}
