using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Microsoft.Win32;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task HydrateStartupManagerAsyncPhase(CancellationToken token, bool forceRefresh, int generation, System.Diagnostics.Stopwatch sw)
    {
        try
        {
            if (!forceRefresh)
            {
                bool displayHydrated = await StartupManagerService.TryWarmDisplaySnapshotAsync(token).ConfigureAwait(false);
                if (displayHydrated && !token.IsCancellationRequested &&
                    generation == _navigationGeneration && _section == "startup")
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        if (token.IsCancellationRequested ||
                            generation != _navigationGeneration ||
                            _section != "startup")
                            return;
                        InvalidateStartupPageCache();
                        SafeTaskService.Forget(ShowSectionAsync("startup"), "startup", "Startup display-cache rerender");
                    });
                }
                if (displayHydrated)
                {
                    LogService.Info("performance",
                        "STARTUP_DISPLAY_HYDRATION queued=true deferredRefreshOwnedByPage=true");
                    return;
                }
            }

            IReadOnlyList<StartupEntry>? previousSnapshot =
                StartupManagerService.TryGetMemoryDisplaySnapshot();
            var items = await StartupManagerService.GetAsync(
                forceRefresh || StartupManagerService.NeedsBackgroundRefresh).ConfigureAwait(false);
            long inventoryMs = sw.ElapsedMilliseconds;

            // Prewarm impact/signature analysis before asking WinUI to render the rows.
            // This keeps the second navigation pass focused on UI materialization only.
            await SystemInsightService.GetStartupInsightsAsync(items, token).ConfigureAwait(false);
            long insightMs = sw.ElapsedMilliseconds - inventoryMs;

            LogService.Info("performance",
                $"STARTUP_HYDRATION_PHASE items={items.Count} inventoryMs={inventoryMs} insightMs={insightMs} totalMs={sw.ElapsedMilliseconds}");

            if (AreStartupInventoriesEquivalent(previousSnapshot, items))
            {
                LogService.Info("performance",
                    $"STARTUP_REDUNDANT_RERENDER_SKIPPED count={items.Count} refreshMs={inventoryMs} sameRecords=true");
                return;
            }

            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "startup") return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "startup")
                    return;
                InvalidateStartupPageCache();
                SafeTaskService.Forget(ShowSectionAsync("startup"), "startup", "Startup hydrated rerender");
            });
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException)
                LogService.Error("Startup inventory hydration failed", ex);
        }
        finally
        {
            _startupHydrationTask = null;
        }
    }
}
