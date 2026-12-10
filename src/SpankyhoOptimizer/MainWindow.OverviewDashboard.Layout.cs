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

        bool queued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "overview" ||
                !ReferenceEquals(_overviewGaugeQueuedHost, host) || _overviewGaugeQueuedToken != token ||
                !ReferenceEquals(_overviewGaugeHost, host) || host.Parent == null || host.Children.Count > 0)
            {
                if (ReferenceEquals(_overviewGaugeQueuedHost, host) && _overviewGaugeQueuedToken == token)
                    _overviewGaugeQueuedHost = null;
                return;
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            // Reference composition: wide 60-second chart followed by six compact
            // gauges in two rows of three. Reuse existing live CPU/RAM/GPU/disk
            // workers; only native WinUI shapes, no bitmap mockups.
            var shell = new StackPanel { Spacing = 8 };
            var mainChart = BuildReferenceMainPerformanceChart();
            shell.Children.Add(mainChart);
            _overviewTelemetryGrid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
            double windowWidth = RootGrid.ActualWidth > 1 ?
                RootGrid.ActualWidth : StartupClientWidth;
            int columns = ReferenceOverviewColumnCount(windowWidth);
            for (int i=0;i<columns;i++)
                _overviewTelemetryGrid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i=0;i<6/columns;i++)
                _overviewTelemetryGrid.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            shell.Children.Add(_overviewTelemetryGrid);

            var panel = new Border {
                Background = ThemeColor(0,0,0,0), BorderThickness = new Thickness(0),
                Padding = new Thickness(0), Child = shell };
            _overviewGaugePanel = panel;
            host.Children.Add(panel);

            // Two cards per dispatcher turn avoid seven chained callbacks.
            // Keep each batch bounded so the first frame and user input remain responsive.
            QueueReferenceOverviewCardBatch(host, token, generation, columns, sw);
        });
        if (!queued && ReferenceEquals(_overviewGaugeQueuedHost, host) &&
            _overviewGaugeQueuedToken == token)
            _overviewGaugeQueuedHost = null;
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
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "overview" ||
                !ReferenceEquals(_overviewMetricsHost, metricsHost) ||
                !ReferenceEquals(_overviewLiveHost, liveHost) || metricsHost.Parent == null || liveHost.Parent == null ||
                metricsHost.Children.Count > 0 || liveHost.Children.Count > 0)
            {
                if ((ReferenceEquals(_overviewCardsQueuedHost, metricsHost) && _overviewCardsQueuedToken == token))
                    _overviewCardsQueuedHost = null;
                return;
            }

            var metricsSw = System.Diagnostics.Stopwatch.StartNew();
            // Hardware identity is already shown directly inside the four live telemetry cards.
            // Keep this legacy host empty/collapsed so Overview remains a single-screen dashboard.
            long metricsStageMs = metricsSw.ElapsedMilliseconds;

            {
                if (token.IsCancellationRequested || _section != "overview" ||
                    !ReferenceEquals(_overviewMetricsHost, metricsHost) ||
                    !ReferenceEquals(_overviewLiveHost, liveHost) ||
                    liveHost.Children.Count > 0)
                {
                    if ((ReferenceEquals(_overviewCardsQueuedHost, metricsHost) && _overviewCardsQueuedToken == token))
                        _overviewCardsQueuedHost = null;
                    return;
                }

                var liveSw = System.Diagnostics.Stopwatch.StartNew();
                var uptimeValue = new TextBlock
                {
                    Text = FormatUptime(),
                    FontSize = 20,
                    FontWeight = FontWeights.Bold,
                    Foreground = TextPrimaryBrush(),
                    TextWrapping = TextWrapping.NoWrap,
                    MaxLines = 1
                };
                _overviewUptimeText = uptimeValue;

                // No second network meter. System/status/changelog are now
                // real, permanently visible cards INSIDE the Overview page.
                _overviewInfoCardsGrid=BuildReferenceInlineSystemCards(refs,uptimeValue);
                liveHost.Children.Add(_overviewInfoCardsGrid);
                SchedulePageScrollPolicyRefresh();
                SafeTaskService.Forget(RefreshOverviewChangelogRowsAsync(token),
                    "overview","Overview inline changelog refresh");
                LogService.Info("visual-qa",
                    "OVERVIEW_INLINE_INFO_READY uniqueCards=3 networkDuplicate=0 flyout=false");
                if ((ReferenceEquals(_overviewCardsQueuedHost, metricsHost) && _overviewCardsQueuedToken == token))
                    _overviewCardsQueuedHost = null;
                long liveStageMs = liveSw.ElapsedMilliseconds;
            }
        });
    }


}
