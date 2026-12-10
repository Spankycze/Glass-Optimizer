using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{

    private static async Task RunParallelScanJsonPhaseAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Worker IPC must deserialize the six-field record even though it also
        // offers a four-argument compatibility constructor.
        var jsonProbe = new RepairDiagnostic("IPC", "Ready", true, "json", "expected", "actual");
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<RepairDiagnostic>(
            System.Text.Json.JsonSerializer.Serialize(jsonProbe));
        if (roundTrip != jsonProbe)
            throw new InvalidOperationException("RepairDiagnostic worker JSON roundtrip failed.");
        InvalidateCache();

        // Simulate an obsolete delayed worker result and a newer scan without
        // reading or changing actual system configuration.
        var obsoleteSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var currentSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<RepairDiagnostic>> obsolete;
        Task<IReadOnlyList<RepairDiagnostic>> current;
        lock (CacheLock)
        {
            obsolete = LoadCachedCoreAsync(_scanGeneration, () => obsoleteSignal.Task);
            _scanInFlight = obsolete;
        }
        InvalidateCache();
        lock (CacheLock)
        {
            current = LoadCachedCoreAsync(_scanGeneration, () => currentSignal.Task);
            _scanInFlight = current;
        }
        var oldValue = new RepairDiagnostic("Old", "Obsolete", false, "");
        var newValue = new RepairDiagnostic("New", "Ready", true, "");
        obsoleteSignal.SetResult([oldValue]);
        _ = await obsolete.ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_scanCache != null || !ReferenceEquals(_scanInFlight, current))
                throw new InvalidOperationException("Obsolete repair scan overwrote current generation.");
        }
        currentSignal.SetResult([newValue]);
        _ = await current.ConfigureAwait(false);
        lock (CacheLock)
        {
            if (_scanCache == null || _scanCache[0].Area != "New" || _scanInFlight != null)
                throw new InvalidOperationException("Latest repair scan did not persist correctly.");
        }
    }

    private static async Task RunParallelScanFailurePhaseAsync()
    {
        // Failed work must clear its in-flight slot so a new scan can retry.
        InvalidateCache();
        var failureSignal = new TaskCompletionSource<IReadOnlyList<RepairDiagnostic>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task<IReadOnlyList<RepairDiagnostic>> failed;
        lock (CacheLock)
        {
            failed = LoadCachedCoreAsync(_scanGeneration, () => failureSignal.Task);
            _scanInFlight = failed;
        }
        failureSignal.SetException(new InvalidOperationException("synthetic failure"));
        try { _ = await failed.ConfigureAwait(false); }
        catch (InvalidOperationException ex) when (ex.Message == "synthetic failure") { }
        lock (CacheLock)
        {
            if (_scanInFlight != null || _scanCache != null)
                throw new InvalidOperationException("Failed scan left poisoned cache.");
        }
        InvalidateCache();
    }
}

