using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchWorkersPhase2AsyncPhase(string[] cli)
    {
        if (HasArg(cli, "--task-scheduler-backend-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(60));
                var scheduler = new TaskSchedulerService();
                var freshSw = System.Diagnostics.Stopwatch.StartNew();
                var tasks = await scheduler.GetAsync(true, cts.Token);
                freshSw.Stop();
                if (tasks.Count == 0) throw new InvalidOperationException("Task Scheduler inventář je prázdný.");

                TaskSchedulerService.ClearMemoryCacheForSmoke();
                // Cold single-task enabled lookup must not enumerate 266+ tasks.
                var directSw = System.Diagnostics.Stopwatch.StartNew();
                bool directState = await scheduler.GetEnabledAsync(tasks[0].Path, cts.Token);
                directSw.Stop();
                if (directState != tasks[0].Enabled)
                    throw new InvalidOperationException("Single-task COM state differs from fresh inventory.");
                bool nextState = await scheduler.GetEnabledAsync(tasks[0].Path, cts.Token);
                bool burstState = await scheduler.GetEnabledAsync(tasks[0].Path, cts.Token);
                if (nextState != tasks[0].Enabled || burstState != tasks[0].Enabled)
                    throw new InvalidOperationException("Burst-enabled state mismatch.");
                var cacheSw = System.Diagnostics.Stopwatch.StartNew();
                var cached = await scheduler.GetAsync(false, cts.Token);
                cacheSw.Stop();

                if (cached.Count != tasks.Count)
                    throw new InvalidOperationException($"Task Scheduler persistent cache count mismatch fresh={tasks.Count} cached={cached.Count}.");
                if (cacheSw.ElapsedMilliseconds > 150)
                    throw new InvalidOperationException($"Task Scheduler persistent cache is too slow: {cacheSw.ElapsedMilliseconds} ms.");
                if (!TaskSchedulerService.NeedsBackgroundRefresh)
                    throw new InvalidOperationException("Task Scheduler persistent snapshot did not request a background refresh.");

                int scansBeforeRefresh = TaskSchedulerService.ScanCountForDiagnostics;
                var refreshA = scheduler.GetAsync(true, cts.Token);
                var refreshB = scheduler.GetAsync(true, cts.Token);
                var refreshedPair = await Task.WhenAll(refreshA, refreshB);
                int refreshScans = TaskSchedulerService.ScanCountForDiagnostics - scansBeforeRefresh;
                if (refreshScans != 1)
                    throw new InvalidOperationException($"Task Scheduler force-refresh single-flight failed: scans={refreshScans}.");
                if (refreshedPair[0].Count != tasks.Count || refreshedPair[1].Count != tasks.Count)
                    throw new InvalidOperationException("Task Scheduler background refresh count mismatch.");
                if (TaskSchedulerService.NeedsBackgroundRefresh)
                    throw new InvalidOperationException("Task Scheduler background refresh left refreshPending set.");

                LogService.Info($"TASK_SCHEDULER_BACKEND_SMOKE_OK tasks={tasks.Count} freshMs={freshSw.ElapsedMilliseconds} directEnabledMs={directSw.ElapsedMilliseconds} persistentMs={cacheSw.ElapsedMilliseconds} refreshScans={refreshScans}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("TASK_SCHEDULER_BACKEND_SMOKE_FAIL", ex); Environment.Exit(46); }
            return true;
        }
        return false;
    }
}
