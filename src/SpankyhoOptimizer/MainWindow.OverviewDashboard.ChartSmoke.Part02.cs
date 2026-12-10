using System;
using System.Linq;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // Detached WinUI collections: isolates point write overhead, not a claim about visible FPS.
    internal static string RunOverviewPointCollectionBenchmark()
    {
        static (double Milliseconds, long Bytes) Measure(bool reuse, bool rolling)
        {
            const int frames = 120;
            const int pointsPerSeries = 48;
            const int seriesCount = 5;
            var series = new PointCollection[seriesCount];
            for (int j = 0; j < series.Length; j++) series[j] = new PointCollection();

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int frame = 0; frame < frames; frame++)
            {
                for (int j = 0; j < series.Length; j++)
                {
                    PointCollection points = series[j];
                    if (!reuse) points.Clear();
                    for (int i = 0; i < pointsPerSeries; i++)
                    {
                        int sample = rolling ? (i + frame) % 47 : i % 47;
                        var next = new Windows.Foundation.Point(38 + i * 10, 78 - sample - j);
                        if (reuse) SetOverviewChartPoint(points, i, next);
                        else points.Add(next);
                    }
                }
            }
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            if (series.Any(x => x.Count != pointsPerSeries))
                throw new InvalidOperationException("Chart benchmark generated incomplete data.");
            return (ticks * 1000d / System.Diagnostics.Stopwatch.Frequency, allocated);
        }

        // Warm up both code paths before reporting results.
        _ = Measure(false, false);
        _ = Measure(true, false);
        var legacySteady = Measure(false, false);
        var reuseSteady = Measure(true, false);
        var legacyRolling = Measure(false, true);
        var reuseRolling = Measure(true, true);
        return $"OVERVIEW_POINT_COLLECTION_BENCH_OK mode=detached-winui frames=120 series=5 points=48 " +
               $"baselineSteadyMs={legacySteady.Milliseconds:0.###} reuseSteadyMs={reuseSteady.Milliseconds:0.###} " +
               $"baselineRollingMs={legacyRolling.Milliseconds:0.###} reuseRollingMs={reuseRolling.Milliseconds:0.###} " +
               $"baselineSteadyBytes={legacySteady.Bytes} reuseSteadyBytes={reuseSteady.Bytes} " +
               $"baselineRollingBytes={legacyRolling.Bytes} reuseRollingBytes={reuseRolling.Bytes}";
    }

    private (double DownMbps, double UpMbps, bool Online, bool BaselineReset, string AdapterLabel) ReadNetworkRates()
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            bool adapterChanged = false;
            if (_overviewNetInterfaces == null || now >= _overviewNetInterfaceRefreshUtc ||
                now < _overviewPrevNetUtc)
            {
                var interfaces = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Where(nic => nic.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback &&
                                  nic.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel &&
                                  nic.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                                  nic.Speed > 0)
                    .ToArray();
                // Only compute topology identity at the already existing 10s
                // refresh; NIC order may change without a topology change.
                string identity = NetworkAdapterIdentity(interfaces.Select(nic => nic.Id));
                adapterChanged = _overviewNetInterfaces != null &&
                    !string.Equals(_overviewNetInterfaceIdentity, identity,
                        StringComparison.OrdinalIgnoreCase);
                _overviewNetInterfaces = interfaces;
                _overviewNetInterfaceIdentity = identity;
                _overviewNetInterfaceRefreshUtc = now.AddSeconds(10);
            }

            long rx = 0, tx = 0;
            bool online = false;
            int measuredAdapterCount = 0;
            string? measuredAdapterName = null;
            _overviewSampleNicIds.Clear();
            foreach (var nic in _overviewNetInterfaces)
            {
                // A cached adapter can go down before the 10-second topology
                // refresh. Do not treat its old byte counters as live traffic,
                // and force a normal enumeration on the next active tick.
                if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up)
                {
                    adapterChanged = true;
                    _overviewNetInterfaceRefreshUtc = now;
                    continue;
                }
                try
                {
                    var stats = nic.GetIPv4Statistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                    online = true;
                    measuredAdapterCount++;
                    measuredAdapterName ??= nic.Name;
                    _overviewSampleNicIds.Add(nic.Id);
                }
                catch (System.Net.NetworkInformation.NetworkInformationException)
                {
                    // Exclude this NIC from this sample and re-discover on the
                    // next tick. The successful-NIC membership below forces
                    // a fresh baseline on both failure and recovery.
                    _overviewNetInterfaceRefreshUtc = now;
                }
            }

            bool measuredSetChanged = !SameNetworkAdapterSet(
                _overviewMeasuredNicIds, _overviewSampleNicIds);
            if (measuredSetChanged)
                _overviewMeasuredNicIds = _overviewSampleNicIds.ToArray();
            bool reset = ShouldResetNetworkRateBaseline(
                _overviewPrevNetUtc, now, _overviewPrevRxBytes,
                _overviewPrevTxBytes, rx, tx, online,
                adapterChanged || measuredSetChanged);
            double seconds = Math.Max(.1, (now - _overviewPrevNetUtc).TotalSeconds);
            double down = reset ? 0 : (rx - _overviewPrevRxBytes) * 8d / seconds / 1_000_000d;
            double up = reset ? 0 : (tx - _overviewPrevTxBytes) * 8d / seconds / 1_000_000d;
            _overviewPrevNetUtc = now;
            _overviewPrevRxBytes = rx;
            _overviewPrevTxBytes = tx;
            return (down, up, online, reset,
                FormatOverviewNetworkAdapterLabel(measuredAdapterCount, measuredAdapterName));
        }
        catch
        {
            // The next successful NIC read must establish a fresh baseline;
            // otherwise a temporary query failure can yield a false traffic spike.
            _overviewPrevNetUtc = default;
            _overviewNetInterfaceRefreshUtc = default;
            _overviewMeasuredNicIds = null;
            return (0, 0, false, true, "Síť odpojena");
        }
    }


}
