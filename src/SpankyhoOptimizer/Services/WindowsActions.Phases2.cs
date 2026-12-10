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

    private static async Task RestartExplorerCoreAsyncPhase(CancellationToken token)
    {
        try
        {
            await Task.Run(async delegate
            {
                bool preserveManagedShortcutOverlay = await RestartExplorerKillPhaseAsync(token).ConfigureAwait(false);
            if (preserveManagedShortcutOverlay)
                PurgeExplorerIconCacheForManagedOverlay();

            string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var startedExplorer = Process.Start(new ProcessStartInfo(explorerExe) { UseShellExecute = true });
            if (startedExplorer == null) throw new InvalidOperationException("Explorer se nepodařilo spustit.");
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                token.ThrowIfCancellationRequested();
                // Even if the first explorer is enough for verification, close
                // every wrapper returned by GetProcessesByName.
                var explorerPresence = RustNativeCore.TryGetNamedProcessAggregate(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" },
                    includeCounters: false);
                bool explorerRunning = explorerPresence is not null
                    ? explorerPresence.Any(process => process.Count > 0)
                    : ProcessSnapshotCleanup.Inspect(
                        () => Process.GetProcessesByName("explorer"), matches => matches.Length > 0);
                if (explorerRunning) { LogService.Info("explorer", "Explorer restart verified."); return; }
                await Task.Delay(200, token);
            }
                throw new InvalidOperationException("Explorer se po restartu znovu nespustil.");
            }, token).ConfigureAwait(false);
        }
        finally
        {
            lock (ExplorerRestartLock)
            {
                _explorerRestartInFlight = null;
            }
        }
    }
}

