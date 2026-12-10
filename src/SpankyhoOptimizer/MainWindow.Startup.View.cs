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
    private async Task BuildStartupManagerAsync(CancellationToken token = default)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        var cachedItems = StartupManagerService.TryGetMemoryDisplaySnapshot();
        if (cachedItems == null && BuildStartupManagerCold(token)) return;

        (var generation, var items, var dataMs, var insightMs, var listSetupMs, var appItems, var systemItems, var enabledCount, var immediateInsights, var immediateInsightRows) = LoadStartupManagerData(token, cachedItems, perf);

(var rows, immediateInsightRows) = BuildStartupRows(appItems, immediateInsights, immediateInsightRows, true);
        // Most visits need only the regular apps. Building view-models for
        // protected Windows/system entries waits until the user expands them.
        _startupVirtualList = null;
        _startupSystemList = null;
        _startupSystemExpander = null;
        _startupSystemRowsLoad = null;

        long rowsMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs;
        LogService.Info("performance",
            $"STARTUP_INSIGHTS_IMMEDIATE rows={immediateInsightRows}/{rows.Length} " +
            $"sameSnapshot={immediateInsights != null} extraUiBatchesStillVerify=true");
        int disabledCount = appItems.Count - enabledCount;
        int orphanedCount = rows.Count(x => x.IsOrphaned);


        (var heroProceeded, var startupDelayDisabled) = BuildStartupHero(token, generation, orphanedCount, appItems, systemItems, enabledCount);
        if (!heroProceeded) return;

        (var heroMs, var delayReadMs, var delayActions) = await BuildStartupDelayAndSectionsAsync(token, perf, generation, dataMs, insightMs, listSetupMs, rowsMs, appItems, rows);

        BuildStartupBackground(token, appItems, systemItems, rows, immediateInsights, immediateInsightRows);

        ContentStack.Children.Add(BuildFlatSectionHeader(
            "Správa startupu",
            "Systémové nastavení a Startup Delay"));

        ContentStack.Children.Add(BuildSectionSurface(
            "startup",
            "Startup Delay",
            startupDelayDisabled ? "Prodleva vypnutá" : "Windows default",
            delayActions));

        long attachMs = perf.ElapsedMilliseconds - dataMs - insightMs - listSetupMs - rowsMs - heroMs - delayReadMs;

        // Always fingerprint the COMPLETE inventory, including the hidden
        // system rows. Hydration already verified this same snapshot; asking
        // the shared insight cache for just the 26 visible app rows generated
        // a second unrelated fingerprint and recomputed every signer.
        // Presentation below still applies insights only to visible app rows.
        SafeTaskService.Forget(
            EnrichStartupInsightsAsync(rows, items, immediateInsights, generation, token),
            "startup",
            "Deferred startup insights");

        if (StartupManagerService.NeedsBackgroundRefresh && _startupHydrationTask == null)
        {
            _startupHydrationTask = HydrateStartupManagerAsync(token, forceRefresh: true);
            SafeTaskService.Forget(_startupHydrationTask, "startup", "Startup persistent snapshot refresh");
        }

    }

    private async Task EnrichStartupInsightsAsync(
        StartupRowViewModel[] rows,
        IReadOnlyList<StartupEntry> items,
        IReadOnlyDictionary<string, StartupInsight>? initiallyRenderedInsights,
        int generation,
        CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var insights = await Task.Run(
                () => SystemInsightService.GetStartupInsightsAsync(items, token),
                token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();

            // The rows were initialized from these exact verified insights.
            // Reapplying an identical dictionary would schedule three more
            // dispatcher turns for 26 unchanged startup buttons. The verifier
            // above still runs so changes to executable stamps are discovered.
            if (initiallyRenderedInsights != null &&
                ReferenceEquals(initiallyRenderedInsights, insights))
            {
                LogService.Info("performance",
                    $"STARTUP_INSIGHTS_DEFERRED reused={rows.Length}/{rows.Length} ms={sw.ElapsedMilliseconds} batches=0 verified=true");
                return;
            }

            int applied = 0;
            void QueueInsightBatch(int start)
            {
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (token.IsCancellationRequested ||
                        generation != _navigationGeneration ||
                        _section != "startup" ||
                        _startupVirtualList?.ItemsSource is not StartupRowViewModel[] currentRows ||
                        !ReferenceEquals(currentRows, rows))
                        return;

                    var batch = System.Diagnostics.Stopwatch.StartNew();
                    int end = Math.Min(start + 12, rows.Length);
                    for (int i = start; i < end; i++)
                    {
                        var row = rows[i];
                        insights.TryGetValue(row.Source.Id, out var insight);
                        row.ApplyInsight(insight);
                        if (insight != null) applied++;
                    }

                    LogService.Info("performance",
                        $"STARTUP_INSIGHTS_BATCH start={start} added={end - start} ms={batch.ElapsedMilliseconds} applied={applied}");

                    if (end < rows.Length)
                    {
                        QueueInsightBatch(end);
                        return;
                    }

                    LogService.Info("performance",
                        $"STARTUP_INSIGHTS_DEFERRED applied={applied}/{rows.Length} ms={sw.ElapsedMilliseconds} batched=true");
                });
            }

            for (int i = 0; i < 40 && _startupVirtualList == null &&
                 !token.IsCancellationRequested &&
                 generation == _navigationGeneration &&
                 _section == "startup"; i++)
                await Task.Delay(25, token).ConfigureAwait(false);

            QueueInsightBatch(0);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("startup", "Deferred startup insights failed", ex); }
    }
}
