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

    private void ScheduleOverviewCardsPhase(Grid metricsHost, Grid liveHost, OverviewTextRefs refs, CancellationToken token, int generation)
    {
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
