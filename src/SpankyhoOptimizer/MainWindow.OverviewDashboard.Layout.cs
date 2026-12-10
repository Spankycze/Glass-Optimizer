using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private void ScheduleOverviewGaugeCards(Grid host, CancellationToken token)
    {
        int generation = _navigationGeneration;
        // A canceled visit can leave the chart shell with only some gauges.
        // Resume the missing gauges when the cached Overview is revisited;
        // do not rebuild the chart or duplicate existing native visuals.
        if (host.Children.Count > 0 && _overviewTelemetryGrid is { Children.Count: 6 }) return;
        if (ReferenceEquals(_overviewGaugeQueuedHost, host) && _overviewGaugeQueuedToken == token) return;
        _overviewGaugeQueuedHost = host;
        _overviewGaugeQueuedToken = token;
        if (host.Children.Count > 0)
        {
            if (_overviewTelemetryGrid is { Children.Count: < 6 })
                QueueReferenceOverviewCardBatch(host, token, generation,
                    _overviewTelemetryGrid.ColumnDefinitions.Count,
                    System.Diagnostics.Stopwatch.StartNew());
            else
                _overviewGaugeQueuedHost = null;
            return;
        }

        ScheduleOverviewGaugeCardsPhase(host, token, generation);
    }

    private void QueueReferenceOverviewCardBatch(
        Grid host, CancellationToken token, int generation, int columns,
        System.Diagnostics.Stopwatch sw)
    {
        bool queued = DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "overview" || !ReferenceEquals(_overviewGaugeQueuedHost, host) ||
                _overviewGaugeQueuedToken != token ||
                !ReferenceEquals(_overviewGaugeHost, host) || host.Parent == null ||
                _overviewTelemetryGrid is not { } grid)
                return;

            int start = grid.Children.Count;
            int end = Math.Min(start + 2, 6);
            var batchTiming = System.Diagnostics.Stopwatch.StartNew();
            for (int index = start; index < end; index++)
            {
                var card = index switch
                {
                    0 => BuildReferenceGauge("CPU", ReferenceCpuAccent(), out _cpuGauge),
                    1 => BuildReferenceGauge("RAM", ReferenceRamAccent(), out _ramGauge),
                    2 => BuildReferenceGauge("GPU", ReferenceGpuAccent(), out _gpuGauge),
                    3 => BuildReferenceGauge("Úložiště", ReferenceDiskAccent(), out _diskGauge),
                    4 => BuildReferenceNetworkCard(),
                    _ => BuildReferenceTemperatureCard()
                };
                Grid.SetColumn(card, index % columns);
                Grid.SetRow(card, index / columns);
                grid.Children.Add(card);
                if (_overviewTextRefs is { } textRefs)
                {
                    var gauge = index switch
                    {
                        0 => _cpuGauge, 1 => _ramGauge,
                        2 => _gpuGauge, 3 => _diskGauge, _ => null
                    };
                    string detail = index switch
                    {
                        0 => textRefs.Cpu.Text, 1 => textRefs.Ram.Text,
                        2 => textRefs.Gpu.Text, 3 => textRefs.Disk.Text, _ => ""
                    };
                    if (gauge != null && detail != "Načítám…")
                        SetOverviewTextIfChanged(gauge.SecondaryText, detail);
                }
            }

            // Normal two-card batches cost 3–6ms; avoid a log write for
            // each frame-sized dispatcher callback unless it exceeds 8ms.
            long batchMs = batchTiming.ElapsedMilliseconds;
            if (batchMs >= 8)
                LogService.Info("performance",
                    $"OVERVIEW_GAUGE_BATCH start={start} cards={end-start} ms={batchMs}");
            if (end < 6)
                QueueReferenceOverviewCardBatch(host, token, generation, columns, sw);
            else
            {
                _overviewGaugeQueuedHost = null;
                // A resize can happen while the three two-card batches run.
                // The final batch must honor the latest window width.
                ReflowOverviewGaugeColumns(RootGrid.ActualWidth);
                SchedulePageScrollPolicyRefresh();
            }
        });
        if (!queued && ReferenceEquals(_overviewGaugeQueuedHost, host) &&
            _overviewGaugeQueuedToken == token)
            _overviewGaugeQueuedHost = null;
    }

    private void ScheduleOverviewCards(
        Grid metricsHost,
        Grid liveHost,
        OverviewTextRefs refs,
        bool compact,
        CancellationToken token)
    {
        int generation = _navigationGeneration;
        if ((liveHost.Children.Count > 0 || metricsHost.Children.Count > 0) ||
            (ReferenceEquals(_overviewCardsQueuedHost, metricsHost) && _overviewCardsQueuedToken == token))
            return;

        _overviewCardsQueuedHost = metricsHost;
        _overviewCardsQueuedToken = token;
        ScheduleOverviewCardsPhase(metricsHost, liveHost, refs, token, generation);
    }


}