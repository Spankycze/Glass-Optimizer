using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void ScheduleStorageTweakCardsPhase(CancellationToken token)
    {
        int generation = _navigationGeneration;
        if (_storageTweakQueuedGeneration == generation || _storageTweakHost == null) return;

        var host = _storageTweakHost;
        var rows = _tweaks
            .GroupBy(t => t.Group)
            .SelectMany(group => group.Select((tweak, index) => new
            {
                Group = group.Key,
                GroupCount = group.Count(),
                Tweak = tweak,
                FirstInGroup = index == 0
            }))
            .ToArray();
        if (_storageTweakNextIndex >= rows.Length) return;

        _storageTweakQueuedGeneration = generation;
        double totalMs = 0;
        int slices = 0;
        void ReleaseQueueTicket()
        {
            if (_storageTweakQueuedGeneration == generation)
                _storageTweakQueuedGeneration = 0;
        }
        void QueueNext(int index)
        {
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "storage" || !ReferenceEquals(_storageTweakHost, host))
                {
                    ReleaseQueueTicket();
                    return;
                }

                var sw = System.Diagnostics.Stopwatch.StartNew();
                int next = index;
                // Bound both duration and card count. Keep two rows per pass so
                // a cancelled/superseded partial batch can resume safely.
                do
                {
                    var row = rows[next++];
                    if (row.FirstInGroup)
                        host.Children.Add(CreateClassicTweakGroupHeader(row.Group, row.GroupCount));
                    host.Children.Add(CreateClassicTweakCard(row.Tweak));
                }
                while (next < rows.Length && next - index < 2 && sw.Elapsed.TotalMilliseconds < 3);

                _storageTweakNextIndex = next;
                slices++;
                totalMs += sw.Elapsed.TotalMilliseconds;
                if (next < rows.Length)
                    QueueNext(next);
                else
                {
                    ReleaseQueueTicket();
                    SchedulePageScrollPolicyRefresh();
                    LogService.Info("performance",
                        $"STORAGE_TWEAKS_DEFERRED totalMs={totalMs:F2} slices={slices} maxPerTick=2 count={rows.Length}");
                }
            }))
                ReleaseQueueTicket();
        }
        QueueNext(_storageTweakNextIndex);
    }
}

