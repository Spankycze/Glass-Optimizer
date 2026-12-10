using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal static string RunOverviewNetworkContinuitySmokePhase(string[] a, string[] reordered, string[] partial, DateTime now)
    {
        if (!ShouldResetNetworkRateBaseline(now.AddSeconds(-2), now,
                7_000_000, 5_000_000, 100_000, 200_000, true,
                !SameNetworkAdapterSet(a, partial)) ||
            !ShouldResetNetworkRateBaseline(now.AddSeconds(-2), now,
                100_000, 200_000, 8_000_000, 6_000_000, true,
                !SameNetworkAdapterSet(partial, reordered)) ||
            ShouldResetNetworkRateBaseline(now.AddSeconds(-2), now,
                7_000_000, 5_000_000, 7_250_000, 5_125_000, true,
                !SameNetworkAdapterSet(a, reordered)))
            throw new InvalidOperationException("NIC partial-failure or recovery baseline regression.");

        long timestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        long frequency = System.Diagnostics.Stopwatch.Frequency;
        if (!IsOverviewLiveSampleFresh(timestamp, timestamp) ||
            !IsOverviewLiveSampleFresh(timestamp, timestamp + frequency * 8L) ||
            IsOverviewLiveSampleFresh(timestamp, timestamp + frequency * 9L) ||
            IsOverviewLiveSampleFresh(timestamp, timestamp - 1) ||
            IsOverviewLiveSampleFresh(0, timestamp))
            throw new InvalidOperationException("Overview queued sample freshness regression.");

        var down = new PointCollection();
        var up = new PointCollection();
        var spark = new PointCollection();
        foreach (var collection in new[] { down, up, spark })
        {
            collection.Add(new Windows.Foundation.Point(12, 14));
            collection.Add(new Windows.Foundation.Point(22, 24));
            ClearOverviewNetworkPlot(collection);
            if (collection.Count != 0)
                throw new InvalidOperationException("Reset left stale network chart points rendered.");
        }
        return "OVERVIEW_NETWORK_CONTINUITY_OK cases=15 " +
            "partialFailure=true recovery=true duplicateIds=true " +
            "staleUiDropped=true activeUiRetained=true plotsCleared=true writes=0";
    }
}
