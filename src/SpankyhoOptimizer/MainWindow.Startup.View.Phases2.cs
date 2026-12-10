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

    private async Task EnrichStartupInsightsAsyncPhase(StartupRowViewModel[] rows, IReadOnlyList<StartupEntry> items, IReadOnlyDictionary<string, StartupInsight>? initiallyRenderedInsights, int generation, CancellationToken token, System.Diagnostics.Stopwatch sw)
    {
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
