using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    private static async Task<(List<StartupEntry> Result, long LocalMs, long TaskMs, Stopwatch Perf)> LoadStartupLocalPhaseAsync(bool forceTaskSchedulerRefresh)
    {
        Interlocked.Increment(ref _loadCount);
        var perf = Stopwatch.StartNew();

        // Registry/startup-folder inventory and Task Scheduler enumeration are independent.
        // Start both together so cold Startup inventory pays max(local, tasks), not local + tasks.
        var schedulerPerf = Stopwatch.StartNew();
        var scheduledTask = new TaskSchedulerService().GetAsync(forceTaskSchedulerRefresh);
        var localPerf = Stopwatch.StartNew();
        var localTask = Task.Run(() =>
        {
            var local = new List<StartupEntry>();
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    foreach (var path in RunPaths)
                    {
                        ReadKey(local, hive, view, path, true);
                        ReadKey(local, hive, view, path + DisabledSuffix, false);
                    }

            ReadStartupFolder(local, Environment.GetFolderPath(Environment.SpecialFolder.Startup));
            ReadStartupFolder(local, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
            return local;
        });

        var result = await localTask.ConfigureAwait(false);
        long localMs = localPerf.ElapsedMilliseconds;
        long taskMs = 0;

        try
        {
            var tasks = await scheduledTask.ConfigureAwait(false);
            taskMs = schedulerPerf.ElapsedMilliseconds;
            foreach (var task in tasks)
            {
                if (!task.StartupTrigger) continue;
                bool canToggle = !task.Enabled || TaskSafetyService.CanDisable(task.Path);
                string command = string.IsNullOrWhiteSpace(task.Executable) ? task.Path : task.Executable;
                result.Add(new StartupEntry(
                    $"task|{task.Path}", task.Name, command, RegistryHive.CurrentUser, string.Empty, task.Enabled,
                    "Task Scheduler", task.Executable, "ScheduledTask", task.Path, canToggle));
            }
        }
        catch (Exception ex)
        {
            taskMs = schedulerPerf.ElapsedMilliseconds;
            LogService.Error("startup", "Startup scheduled-task inventory failed", ex);
        }
        return (result, localMs, taskMs, perf);
    }

    private static (StartupEntry[] Final, long FinalizeMs) FinalizeStartupInventoryPhase(List<StartupEntry> result)
    {
        var finalizePerf = Stopwatch.StartNew();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<StartupEntry>(result.Count);
        foreach (var item in result)
        {
            if (seenIds.Add(item.Id))
                unique.Add(item);
        }
        unique.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        StartupEntry[] final = unique.ToArray();
        long finalizeMs = finalizePerf.ElapsedMilliseconds;
        return (final, finalizeMs);
    }

    private static bool PublishStartupInventoryPhase(StartupEntry[] final, int generation)
    {
        bool publish = PublishStartupCachePhase(final, generation);
        if (publish)
        {
            var (deltaStale, deltaRevision) = PublishStartupDeltaPhase(final, generation);
            if (deltaStale) return true;
            PublishStartupDeltaBaselinePhase(final, deltaRevision, generation);
        }
        return false;
    }
}

