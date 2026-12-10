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

    private static async Task<bool> RestartExplorerKillPhaseAsync(CancellationToken token)
    {
                bool preserveManagedShortcutOverlay = ShortcutAppearanceService.PrepareManagedOverlayForExplorerRestart();
            IReadOnlySet<string> explorerName = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" };
            IReadOnlyList<(string Name, int Id)>? nativeExplorers =
                RustNativeCore.TryGetNamedProcessIds(explorerName);
            Process[]? processesByName = nativeExplorers is null
                ? Process.GetProcessesByName("explorer")
                : null;
            try
            {
            var exitTasks = new List<Task>(nativeExplorers?.Count ?? processesByName!.Length);
            if (nativeExplorers is not null)
            {
                foreach (var candidate in nativeExplorers)
                {
                    Process? process = null;
                    bool handedToExitWaiter = false;
                    try
                    {
                        process = Process.GetProcessById(candidate.Id);
                        if (!string.Equals(process.ProcessName, candidate.Name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (process.HasExited) continue;
                        process.Kill();
                        exitTasks.Add(WaitForExplorerExitAndDisposeAsync(process, token));
                        handedToExitWaiter = true;
                    }
                    catch (InvalidOperationException)
                    {
                        // Process exited between the native snapshot and opening its managed handle.
                    }
                    catch (Exception ex) { LogService.Error("explorer", "Explorer kill failed", ex); }
                    finally { if (!handedToExitWaiter) process?.Dispose(); }
                }
            }
            else
            {
                foreach (Process process in processesByName!)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                            exitTasks.Add(WaitForExplorerExitAsync(process, token));
                        }
                    }
                    catch (InvalidOperationException) { /* Process exited during enumeration. */ }
                    catch (Exception ex) { LogService.Error("explorer", "Explorer kill failed", ex); }
                }
            }
            if (exitTasks.Count > 0)
                await Task.WhenAll(exitTasks).ConfigureAwait(false);
            }
            finally
            {
                if (processesByName is not null)
                    ProcessSnapshotCleanup.DisposeAll(processesByName);
            }
        return preserveManagedShortcutOverlay;
    }
}

