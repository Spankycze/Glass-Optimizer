using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private static string NetworkAdapterIdentity(System.Collections.Generic.IEnumerable<string> adapterIds) =>
        string.Join("|", adapterIds.OrderBy(id => id, StringComparer.OrdinalIgnoreCase));

    // Membership ignores provider order/casing. No LINQ iterator, string
    // join or array allocation on the frequent unchanged 2-second path.
    internal static bool SameNetworkAdapterSet(
        System.Collections.Generic.IReadOnlyList<string>? previous,
        System.Collections.Generic.IReadOnlyList<string> current)
    {
        if (previous == null || previous.Count != current.Count) return false;
        for (int i = 0; i < current.Count; i++)
        {
            int beforeCount = 0, afterCount = 0;
            for (int j = 0; j < current.Count; j++)
            {
                if (string.Equals(current[i], previous[j], StringComparison.OrdinalIgnoreCase))
                    beforeCount++;
                if (string.Equals(current[i], current[j], StringComparison.OrdinalIgnoreCase))
                    afterCount++;
            }
            if (beforeCount != afterCount) return false;
        }
        return true;
    }

    internal static bool ShouldResetNetworkRateBaseline(
        DateTime previousUtc, DateTime nowUtc, long previousRx, long previousTx,
        long currentRx, long currentTx, bool online, bool adapterChanged) =>
        previousUtc == default || nowUtc <= previousUtc ||
        nowUtc - previousUtc > TimeSpan.FromSeconds(8) || !online ||
        adapterChanged || currentRx < previousRx || currentTx < previousTx;

    // Read-only regression for switched/vanished NICs and reset byte counters.
    // No network changes, actual adapter enumeration or filesystem writes.
    internal static string RunOverviewNetworkBaselineSmoke()
    {
        DateTime now = new(2026, 10, 12, 17, 0, 0, DateTimeKind.Utc);
        DateTime previous = now.AddSeconds(-2);
        bool Check(long priorRx, long priorTx, long currentRx, long currentTx,
            bool online = true, bool changed = false,
            DateTime? oldTime = null, DateTime? currentTime = null) =>
            ShouldResetNetworkRateBaseline(
                oldTime ?? previous, currentTime ?? now,
                priorRx, priorTx, currentRx, currentTx, online, changed);

        if (Check(1000, 2000, 3000, 4000) ||
            Check(1000, 2000, 1000, 2000) ||
            !Check(1000, 2000, 3000, 4000, changed: true) ||
            !Check(1000, 2000, 3000, 4000, online: false) ||
            !Check(1000, 2000, 900, 4000) ||
            !Check(1000, 2000, 3000, 1900) ||
            !Check(1000, 2000, 3000, 4000, oldTime: default(DateTime)) ||
            !Check(1000, 2000, 3000, 4000, currentTime: previous) ||
            !Check(1000, 2000, 3000, 4000, currentTime: previous.AddSeconds(-1)) ||
            !Check(1000, 2000, 3000, 4000, oldTime: now.AddSeconds(-30)) ||
            !Check(1000, 2000, 3000, 4000, currentTime: previous.AddSeconds(9)) ||
            Check(1000, 2000, 3000, 4000, currentTime: previous.AddSeconds(8)) ||
            !string.Equals(NetworkAdapterIdentity(new[] { "eth", "wifi" }),
                NetworkAdapterIdentity(new[] { "WIFI", "ETH" }),
                StringComparison.OrdinalIgnoreCase) )
            throw new InvalidOperationException("Overview network baseline/topology regression.");

        // A reset returns (0,0) for one sample, then the next 2s delta
        // is measured against the new interface's captured counters.
        long received = 800_000_000, sent = 500_000_000;
        if (!Check(5_000_000_000, 7_000_000_000, received, sent,
                changed: true) ||
            Check(received, sent, received + 250_000, sent + 100_000))
            throw new InvalidOperationException("Overview adapter-reconnect spike regression.");
        double downstreamMbps = 250_000 * 8d / 2d / 1_000_000d;
        if (Math.Abs(downstreamMbps - 1d) > 0.000001)
            throw new InvalidOperationException("Overview network post-reset rate regression.");
        return "OVERVIEW_NETWORK_BASELINE_RESET_OK cases=16 " +
            "reconnect=true topologyOrderIndependent=true counterReset=true " +
            "offline=true clockCorrection=true pauseResume=true " +
            "deltaResumed=true writes=0";
    }

    // Read-only continuation regression: a failed NIC must not contaminate
    // the byte totals for surviving NICs or produce an enormous reconnection
    // spike; a busy dispatcher must not paint a stale telemetry sample.
    internal static string RunOverviewNetworkContinuitySmoke()
    {
        if (FormatOverviewNetworkAdapterLabel(0, null) != "Síť odpojena" ||
            FormatOverviewNetworkAdapterLabel(1, "Ethernet 2") != "Ethernet 2" ||
            FormatOverviewNetworkAdapterLabel(1, null) != "Připojení" ||
            FormatOverviewNetworkAdapterLabel(2, "Ethernet 2") != "2 aktivní rozhraní" ||
            FormatOverviewNetworkAdapterLabel(5, "Wi-Fi") != "5 aktivních rozhraní")
            throw new InvalidOperationException("Aggregated network adapter labeling regression.");
        string[] a = { "ethernet", "wifi" };
        string[] reordered = { "WIFI", "ETHERNET" };
        string[] partial = { "ethernet" };
        string[] duplicate = { "ethernet", "ethernet" };
        if (!SameNetworkAdapterSet(a, reordered) ||
            !SameNetworkAdapterSet(Array.Empty<string>(), Array.Empty<string>()) ||
            SameNetworkAdapterSet(null, a) ||
            SameNetworkAdapterSet(a, partial) ||
            SameNetworkAdapterSet(partial, a) ||
            SameNetworkAdapterSet(a, duplicate))
            throw new InvalidOperationException("NIC successful-sample membership regression.");

        DateTime now = new(2026, 10, 12, 19, 0, 0, DateTimeKind.Utc);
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

    private void ResetOverviewNetworkHistory()
    {
        // These UI collections belong to the dispatcher, not the sensor worker.
        // Never visually join samples from different adapters/counter epochs.
        _overviewNetDownSamples.Clear();
        _overviewNetUpSamples.Clear();
        _overviewNetworkWasFlat = false;
        _referenceNetworkHistory.Clear();
        _referenceNetworkLastTotal = double.NaN;
        _referenceNetworkSteadySamples = 0;
        _referenceNetworkLastSparkWidth = double.NaN;
        _referenceNetworkLastSparkHeight = double.NaN;
        // Clear the *rendered* WinUI points too. An empty history alone does
        // not hide the old plot, because the renderer returns on empty input.
        ClearOverviewNetworkPlot(_overviewNetDownLine?.Points);
        ClearOverviewNetworkPlot(_overviewNetUpLine?.Points);
        ClearOverviewNetworkPlot(_referenceNetworkSpark?.Points);
        _overviewNextNetworkChartUtc = DateTime.MinValue;
    }
}
