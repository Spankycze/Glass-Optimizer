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
    internal static void RunStartupHydrationPolicySmoke()
    {
        var entry = new StartupEntry("startup-smoke", "Smoke", "smoke.exe",
            RegistryHive.CurrentUser, @"Software\Smoke", true, "Smoke",
            "smoke.exe");
        StartupEntry[] original = [entry];
        StartupEntry[] unchanged = [entry with { }];
        if (!AreStartupInventoriesEquivalent(original, unchanged) ||
            !AreStartupInventoriesEquivalent(original, original) ||
            AreStartupInventoriesEquivalent(null, original) ||
            AreStartupInventoriesEquivalent(original, Array.Empty<StartupEntry>()) ||
            AreStartupInventoriesEquivalent(original, new[] { entry with { Enabled = false } }) ||
            AreStartupInventoriesEquivalent(original, new[] { entry with { Command = "new.exe" } }) ||
            AreStartupInventoriesEquivalent(original, new[] { entry with { CanToggle = false } }))
            throw new InvalidOperationException("Startup refresh policy failed to detect inventory drift.");
        LogService.Info("startup",
            "STARTUP_HYDRATION_POLICY_SMOKE_OK unchanged=skip enabledChange=rerender commandChange=rerender canToggleChange=rerender");
    }

    internal async Task RunStartupRenderSmokeAsync()
    {
        RunStartupHydrationPolicySmoke();
        LogService.Info("performance", StartupManagerService.RunOrphanedRegistryCommandSmoke());
        // Check the UI integration separately: Core has no ViewModel reference.
        // The missing target is synthetic; this never touches the real Run key.
        string orphanPath = Path.Combine(Path.GetTempPath(),
            "SpankyMissingStartup" + Guid.NewGuid().ToString("N"), "Notion.exe");
        var orphan = new StartupRowViewModel(
            new StartupEntry("orphan-smoke", "Notion", $"\"{orphanPath}\" --processStart",
                RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run",
                true, "Neznámý vydavatel", orphanPath),
            insight: null, static (_, _) => { });
        if (!orphan.IsOrphaned || !orphan.Subtitle.Contains("CHYBÍ SOUBOR", StringComparison.Ordinal))
            throw new InvalidOperationException("Startup missing target was not shown as orphaned in its actual UI ViewModel.");
        LogService.Info("performance", StartupRowViewModel.RunOrphanPathReadOnlyBenchmark());
        LogService.Info("performance", SystemInsightService.RunStartupInsightPreparationBenchmark());
        LogService.Info("performance", SystemInsightService.RunStartupSignatureCacheSmoke());
        // Rebuild Startup inventory, but reuse Task Scheduler's own fresh/persistent cache.
        // Task Scheduler force-refresh/single-flight is covered by its dedicated smoke gate.
        var items = await StartupManagerService.GetAsync(forceRefresh: true, forceTaskSchedulerRefresh: false);
        _ = await SystemInsightService.GetStartupInsightsAsync(items, CancellationToken.None);
        if (SystemInsightService.TryGetStartupInsightsForExactSnapshot(items) is not { Count: > 0 })
            throw new InvalidOperationException("Precomputed startup insights were not cached for their exact inventory.");
        var alteredInventory = items.ToArray();
        alteredInventory[0] = alteredInventory[0] with { Enabled = !alteredInventory[0].Enabled };
        if (SystemInsightService.TryGetStartupInsightsForExactSnapshot(alteredInventory) != null)
            throw new InvalidOperationException("Cached UI insights accepted a changed inventory instance.");
        InvalidateStartupPageCache();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("startup");
        sw.Stop();
        if (sw.ElapsedMilliseconds > 140)
            throw new InvalidOperationException($"Startup render too slow with warm data: {sw.ElapsedMilliseconds} ms.");
        int expectedSystem = items.Count(IsWindowsSystemStartupEntry);
        int expectedApps = items.Count - expectedSystem;
        // The lists are intentionally attached at Low dispatcher priority after first paint.
        // Allow enough time for a busy release-smoke run without turning scheduler jitter into a false failure.
        for (int i = 0; i < 120 && _startupVirtualList == null; i++)
            await Task.Delay(25);

        if (_startupVirtualList?.ItemsSource is not StartupRowViewModel[] rows || rows.Length != expectedApps)
            throw new InvalidOperationException(
                $"Startup app filter mismatch rows={(_startupVirtualList?.ItemsSource as StartupRowViewModel[])?.Length ?? -1} expectedApps={expectedApps}.");

        StartupRowViewModel[] systemRows = Array.Empty<StartupRowViewModel>();
        if (expectedSystem > 0)
        {
            for (int i = 0; i < 120 && _startupSystemExpander == null; i++)
                await Task.Delay(25);
            if (_startupSystemExpander == null || _startupSystemList != null)
                throw new InvalidOperationException("System startup list must remain lazy until expanded.");
            _startupSystemExpander.IsExpanded = true;
            for (int i = 0; i < 120 && _startupSystemList == null; i++)
                await Task.Delay(25);

            if (_startupSystemList?.ItemsSource is not StartupRowViewModel[] renderedSystemRows || renderedSystemRows.Length != expectedSystem)
                throw new InvalidOperationException(
                    $"Startup system filter mismatch rows={(_startupSystemList?.ItemsSource as StartupRowViewModel[])?.Length ?? -1} expectedSystem={expectedSystem}.");
            systemRows = renderedSystemRows;
        }

        if (_startupVirtualList.ItemTemplate == null ||
            (expectedSystem > 0 && _startupSystemList?.ItemTemplate == null))
            throw new InvalidOperationException("Startup render is missing its DataTemplate.");

        if (rows.Any(x => x.Impact.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) ||
            systemRows.Any(x => x.Impact.Equals("Unknown", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Warm Startup view did not apply same-inventory insights immediately.");
        if (rows.Length > 0)
        {
            for (int i = 0; i < 40 && rows.All(x => x.Impact.Equals("Unknown", StringComparison.OrdinalIgnoreCase)); i++)
                await Task.Delay(25);
            if (rows.All(x => x.Impact.Equals("Unknown", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Startup deferred insights did not enrich any rendered app row.");
        }

        LogService.Info("performance",
            $"STARTUP_RENDER_SMOKE_OK renderMs={sw.ElapsedMilliseconds} apps={expectedApps} system={expectedSystem} total={items.Count} filtered=true virtualized=true");
    }

    private async Task HydrateStartupManagerAfterFirstFrameAsync(CancellationToken token, int generation)
    {
        try
        {
            await Task.Delay(150, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "startup")
                return;
            await HydrateStartupManagerAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (generation != _navigationGeneration || _section != "startup")
                _startupHydrationTask = null;
        }
    }

    private async Task HydrateStartupManagerAsync(CancellationToken token, bool forceRefresh = false)
    {
        int generation = _navigationGeneration;
        var sw = System.Diagnostics.Stopwatch.StartNew();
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
