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

    private async Task<long> RunOverviewCacheReusePhaseAsyncPhase()
    {
        // The user's current compact Overview has one reference chart and one
        // network card, not duplicate detached legacy charts. Keep legacy
        // renderers available for other callers without running them live.
        if (_overviewCpuChartLine != null || _overviewNetDownLine != null ||
            _overviewNetUpLine != null || _overviewNetworkStatusText != null ||
            _overviewNetworkSpeedText != null)
            throw new InvalidOperationException(
                "Compact Overview unexpectedly materialized duplicate legacy chart/network visuals.");
        LogService.Info("performance", "OVERVIEW_LEGACY_HIDDEN_SKIP_SMOKE_OK performance=true network=true");
        // Stroke and glow must own distinct native PathGeometry/PointCollections.
        // Sharing WinUI geometry previously caused native failures.
        if (_referenceCpuPlot == null || _referenceCpuGlow == null ||
            ReferenceEquals(_referenceCpuPlot.Visual.Data, _referenceCpuGlow.Visual.Data))
            throw new InvalidOperationException("Reference plot strokes must own independent native geometries.");
        LogService.Info("regression", "REFERENCE_PLOT_INDEPENDENT_STROKES_OK");
        var firstRoot = _overviewPageCache[0];
        var firstCpuGauge = _cpuGauge;
        await ShowSectionAsync("settings");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        await ShowSectionAsync("overview");
        long attachMs = sw.ElapsedMilliseconds;

        if (_overviewPageCache == null || _overviewTextRefs == null)
            throw new InvalidOperationException("Overview cache disappeared before reuse.");
        if (!ReferenceEquals(_overviewPageCache[0], firstRoot))
            throw new InvalidOperationException("Overview cached UI tree was rebuilt instead of reused.");
        if (!ReferenceEquals(_cpuGauge, firstCpuGauge))
            throw new InvalidOperationException("Overview gauge composition objects were rebuilt instead of reused.");
        if (!ContentStack.Children.Cast<UIElement>().Any(x => ReferenceEquals(x, firstRoot)))
            throw new InvalidOperationException("Overview cached root was not reattached.");
        if (attachMs > 25)
        {
            // A single scheduler/GC spike must not fail the release. Preserve the
            // 25 ms limit, but require the median of three measured cache hits to pass.
            long[] samples = { attachMs, 0, 0 };
            for (int sample = 1; sample < samples.Length; sample++)
            {
                await ShowSectionAsync("settings");
                sw.Restart();
                await ShowSectionAsync("overview");
                samples[sample] = sw.ElapsedMilliseconds;
            }
            Array.Sort(samples);
            LogService.Info("performance", $"OVERVIEW_CACHE_LATENCY_RECHECK medianMs={samples[1]} minMs={samples[0]} maxMs={samples[2]}");
            if (samples[1] > 25)
                throw new InvalidOperationException($"Overview cached navigation persistently slow: median {samples[1]} ms.");
        }
        return attachMs;
    }
}

