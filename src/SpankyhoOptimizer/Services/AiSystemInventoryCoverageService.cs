using System;
using System.Diagnostics;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

// Full OS inventory, not an allowlist-only count. This observes ALL installed
// services, scheduled tasks and kernel drivers; write admission remains separate.
internal sealed class AiSystemInventoryCoverageService
{
    internal sealed record Snapshot(
        DateTime UpdatedUtc,
        int ServicesObserved,
        int ServicesStopped,
        int TasksObserved,
        int TasksDisabled,
        int DriversObserved,
        int DriversStopped,
        double ScanElapsedMs = 0,
        int? PnpDevicesObserved = null,
        int? PnpDevicesPresent = null,
        int? PnpDevicesDisabled = null,
        int? PnpDevicesNotPresent = null,
        int? PnpDevicesOtherProblems = null);
    private static readonly string StatusPath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer", "ai-system-inventory-health.json");
    private long _lastStamp;
    private bool _lastScanFailed;
    internal Snapshot? Current { get; private set; }

    internal async Task TickAsync(bool enabled, bool foregroundPressure, CancellationToken token)
    {
        if (!enabled || foregroundPressure) return;
        long now = Stopwatch.GetTimestamp();
        // Full Windows inventory is read-only and never urgent. Do not let
        // its Task Scheduler COM scan compete with an active game, memory
        // pressure or time-critical AI priority sampling.
        TimeSpan cadence = _lastScanFailed
            ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(10);
        if (_lastStamp != 0 &&
            Stopwatch.GetElapsedTime(_lastStamp, now) < cadence)
            return;
        _lastStamp = now;

        try
        {
            var services = RustNativeCore.TryGetServiceStatusSnapshot();
            var drivers = RustNativeCore.TryGetDriverStatusSnapshot();
            if (services == null || drivers == null)
                throw new InvalidOperationException("NativeCore SCM inventory unavailable.");
            // Reuse the existing Task Scheduler cached inventory and its
            // single-flight COM loader instead of introducing a new scanner.
            var scheduler = new TaskSchedulerService();
            var tasks = TaskSchedulerService.TryGetBasicFreshSnapshot() ??
                await scheduler.GetBasicAsync(forceRefresh: false, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // Device Manager is a different object model from kernel-driver
            // SERVICES. The NativeCore SetupAPI coverage includes disconnected
            // nodes and explicitly marks presence; failure cannot authorize a
            // device mutation.
            var pnp = RustNativeCore.TryGetPnpCoverage(token);
            int? observed = pnp?.Count;
            int? present = pnp?.Count(x => x.Present);
            int? disabled = pnp?.Count(x => x.ProblemCode == 22);
            int? absent = pnp?.Count(x => !x.Present);
            int? problems = pnp?.Count(x =>
                x.Present && x.ProblemCode != 0 && x.ProblemCode != 22);
            var snapshot = new Snapshot(
                DateTime.UtcNow,
                services.Count,
                services.Values.Count(s => s == ServiceControllerStatus.Stopped),
                tasks.Count,
                tasks.Count(t => !t.Enabled),
                drivers.Count,
                drivers.Values.Count(s => s == ServiceControllerStatus.Stopped),
                Math.Round(Stopwatch.GetElapsedTime(now).TotalMilliseconds, 1),
                observed, present, disabled, absent, problems);
            AtomicFileService.WriteAllBytesAtomic(StatusPath,
                JsonSerializer.SerializeToUtf8Bytes(snapshot));
            Current = snapshot;
            _lastScanFailed = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _lastScanFailed = true;
            // A failed inventory scan must not remove prior evidence or
            // accidentally authorize an OS mutation from missing telemetry.
            LogService.Error("ai-system", "Full system inventory scan failed", ex);
        }
    }

}
