using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RunLiveMetricsLoopAsyncPhase(CancellationToken token)
    {
        int faults = 0;
        while (true)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                await RunLiveMetricsSamplingAsync(token).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Only consecutive fast failures mean a crash loop; a run that
                // already sampled for a minute is treated as recovered.
                faults = System.Diagnostics.Stopwatch
                    .GetElapsedTime(started, System.Diagnostics.Stopwatch.GetTimestamp())
                    >= TimeSpan.FromMinutes(1) ? 1 : faults + 1;
                if (faults > LiveMetricsFaultRestarts)
                {
                    LogService.Info("performance",
                        "LIVE_METRICS_LOOP_DISABLED faults=" + faults + " " + ex.GetType().Name);
                    return;
                }
                LogService.Info("performance",
                    "LIVE_METRICS_LOOP_FAULT retry=" + faults + " " + ex.GetType().Name);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(faults * 5L), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}

