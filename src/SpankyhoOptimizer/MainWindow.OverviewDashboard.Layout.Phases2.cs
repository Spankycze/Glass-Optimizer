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

    private void ScheduleOverviewGaugeCardsPhase(Grid host, CancellationToken token, int generation)
    {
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
}
