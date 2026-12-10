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

    private static async Task SetExistingDefenderTasksAsyncPhase(bool enabled, CancellationToken token)
    {
        string[] desiredPaths =
        {
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Cache Maintenance",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Cleanup",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Scheduled Scan",
            "\\Microsoft\\Windows\\Windows Defender\\Windows Defender Verification"
        };

        var scheduler = new TaskSchedulerService();
        IReadOnlyList<TaskInfo> inventory = await scheduler.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
        var existing = desiredPaths
            .Where(path => inventory.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            .Select(path => (Path: path, Enabled: enabled))
            .ToArray();

        if (existing.Length == 0)
        {
            LogService.Info("defender", "DEFENDER_TASKS_NOT_PRESENT");
            return;
        }

        string[] errors = await scheduler.SetEnabledBatchAsync(existing, token).ConfigureAwait(false);
        if (errors.Length > 0)
            throw new InvalidOperationException(
                "Defender scheduled task změna nebyla plně ověřena: " + string.Join(" | ", errors));

        IReadOnlyList<TaskInfo> verified = await scheduler.GetBasicAsync(forceRefresh: true, token).ConfigureAwait(false);
        string[] mismatched = existing
            .Where(change =>
            {
                TaskInfo? item = verified.FirstOrDefault(x => x.Path.Equals(change.Path, StringComparison.OrdinalIgnoreCase));
                return item == null || item.Enabled != change.Enabled;
            })
            .Select(change => change.Path)
            .ToArray();

        if (mismatched.Length > 0)
            throw new InvalidOperationException(
                $"Defender scheduled task read-back nesouhlasí pro: {string.Join(", ", mismatched)}");
    }
}

