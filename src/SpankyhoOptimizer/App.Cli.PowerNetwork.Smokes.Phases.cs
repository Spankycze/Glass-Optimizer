using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task RunStartupInventoryPhaseAsync()
    {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
                StartupManagerService.InvalidateCache();
                int loadsBefore = StartupManagerService.LoadCountForDiagnostics;
                var first = StartupManagerService.GetAsync(forceRefresh: true, forceTaskSchedulerRefresh: true);
                var second = StartupManagerService.GetAsync(forceRefresh: true, forceTaskSchedulerRefresh: true);
                var pair = await Task.WhenAll(first, second).WaitAsync(cts.Token);
                var items = pair[0];
                int loads = StartupManagerService.LoadCountForDiagnostics - loadsBefore;
                if (loads != 1)
                    throw new InvalidOperationException($"Startup inventory single-flight failed: loads={loads}.");
                if (!ReferenceEquals(pair[0], pair[1]) && !pair[0].SequenceEqual(pair[1]))
                    throw new InvalidOperationException("Startup inventory concurrent results differ.");
                if (items.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
                    throw new InvalidOperationException("Startup inventory contains duplicate IDs.");
                if (items.Any(x => x.SourceKind is not ("Registry" or "StartupFolder" or "ScheduledTask")))
                    throw new InvalidOperationException("Startup inventory contains unknown source type.");

                StartupManagerService.ClearMemoryCacheForSmoke();
                var persistentSw = System.Diagnostics.Stopwatch.StartNew();
                var persisted = StartupManagerService.TryGetFreshSnapshot();
                persistentSw.Stop();
                if (persisted == null || persisted.Count != items.Count)
                    throw new InvalidOperationException("Startup persistent snapshot did not hydrate the inventory.");
                if (!StartupManagerService.NeedsBackgroundRefresh)
                    throw new InvalidOperationException("Startup persistent snapshot did not request a background refresh.");
                if (persistentSw.ElapsedMilliseconds > 100)
                    throw new InvalidOperationException($"Startup persistent snapshot too slow: {persistentSw.ElapsedMilliseconds} ms.");

                // Verify the real asynchronous public entrypoint too. A cold
                // caller must not synchronously read JSON on the UI thread;
                // all consumers share the same restored snapshot and do not
                // enumerate Task Scheduler again.
                StartupManagerService.ClearMemoryCacheForSmoke();
                int loadsBeforeDisk = StartupManagerService.LoadCountForDiagnostics;
                int taskScansBeforeDisk = TaskSchedulerService.ScanCountForDiagnostics;
                var callerSw = System.Diagnostics.Stopwatch.StartNew();
                var diskFlights = Enumerable.Range(0, 8)
                    .Select(_ => StartupManagerService.GetAsync()).ToArray();
                long callerMs = callerSw.ElapsedMilliseconds;
                var diskResults = await Task.WhenAll(diskFlights).WaitAsync(cts.Token);
                if (diskResults.Any(x => x.Count != items.Count ||
                        !ReferenceEquals(x, diskResults[0])) ||
                    StartupManagerService.LoadCountForDiagnostics != loadsBeforeDisk ||
                    TaskSchedulerService.ScanCountForDiagnostics != taskScansBeforeDisk ||
                    !StartupManagerService.NeedsBackgroundRefresh)
                    throw new InvalidOperationException(
                        "Startup async persistent hydration did not share one disk snapshot without task rescans.");
                if (callerMs > 100)
                    throw new InvalidOperationException(
                        $"Startup GetAsync blocked its callers: {callerMs} ms.");
                LogService.Info($"STARTUP_ASYNC_DISK_SMOKE_OK readers=8 callerMs={callerMs} taskRescans=0 loads=0");

                int taskScansBeforeBackground = TaskSchedulerService.ScanCountForDiagnostics;
                var backgroundSw = System.Diagnostics.Stopwatch.StartNew();
                var refreshed = await StartupManagerService.GetAsync(
                    forceRefresh: true,
                    forceTaskSchedulerRefresh: false).WaitAsync(cts.Token);
                backgroundSw.Stop();
                int taskScansAfterBackground = TaskSchedulerService.ScanCountForDiagnostics;
                if (taskScansAfterBackground != taskScansBeforeBackground)
                    throw new InvalidOperationException(
                        $"Startup background refresh unexpectedly rescanned Task Scheduler: before={taskScansBeforeBackground} after={taskScansAfterBackground}.");
                if (refreshed.Count != items.Count)
                    throw new InvalidOperationException(
                        $"Startup background refresh count mismatch: fresh={items.Count} refreshed={refreshed.Count}.");
                if (StartupManagerService.NeedsBackgroundRefresh)
                    throw new InvalidOperationException("Startup background refresh did not clear refresh-pending state.");

                LogService.Info($"STARTUP_INVENTORY_SMOKE_OK total={items.Count} registry={items.Count(x => x.SourceKind == "Registry")} folders={items.Count(x => x.SourceKind == "StartupFolder")} tasks={items.Count(x => x.SourceKind == "ScheduledTask")} loads={loads} persistentMs={persistentSw.ElapsedMilliseconds} backgroundMs={backgroundSw.ElapsedMilliseconds} taskRescans={taskScansAfterBackground - taskScansBeforeBackground}");
                Environment.Exit(0);
    }
}

