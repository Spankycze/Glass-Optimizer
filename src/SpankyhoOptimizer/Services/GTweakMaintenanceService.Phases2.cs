using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakMaintenanceService
{

    private static async Task ClearExplorerCacheAsyncPhase(bool clearIconCache, bool clearThumbnailCache, CancellationToken token, string local, string explorerCache, bool explorerStopped, bool explorerRestarted)
    {
        try
        {
            explorerStopped = await ClearExplorerStopPhaseAsync(local, explorerCache, clearIconCache, clearThumbnailCache, token);

            await WindowsActions.RestartExplorerAsync(token).ConfigureAwait(false);
            explorerRestarted = true;
            LogService.Info("storage", $"Explorer cache rebuilt icons={clearIconCache} thumbnails={clearThumbnailCache}");
        }
        finally
        {
            if (explorerStopped && !explorerRestarted)
            {
                // Cancellation after Kill must not strand the user's desktop shell.
                // Do not kill Explorer again: start it only if it is still absent.
                try
                {
                    var explorerPresence = RustNativeCore.TryGetNamedProcessAggregate(
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" },
                        includeCounters: false);
                    bool running = explorerPresence is not null
                        ? explorerPresence.Any(process => process.Count > 0)
                        : ProcessSnapshotCleanup.Inspect(
                            () => Process.GetProcessesByName("explorer"), processes => processes.Length > 0);
                    if (!running)
                    {
                        string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                        using Process? restored = Process.Start(new ProcessStartInfo(explorerExe)
                        {
                            UseShellExecute = true
                        });
                        if (restored is null)
                            LogService.Info("storage", "Explorer recovery returned no process handle.");
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("storage", "Explorer recovery after cache cleanup interruption failed", ex);
                }
            }
        }
    }
}
