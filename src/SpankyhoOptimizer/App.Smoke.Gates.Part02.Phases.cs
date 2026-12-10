using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private static async Task RunDnsBenchmarkSmokeGateAsyncPhase()
    {
        await RunSmokeGateAsync("DNS_BENCHMARK_SMOKE", async () =>
        {
            using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(25));
            var results = await DnsBenchmarkService.RunSmokeAsync(cts.Token);
            var alive = results.Where(x => x.IsAlive).ToArray();
            if (results.Count < 8)
                throw new InvalidOperationException($"DNS benchmark returned too few smoke resolvers: {results.Count}.");
            if (alive.Length == 0)
            {
                // The test machine may explicitly deny direct port-53
                // sockets while ordinary OS name resolution still works.
                // Never change its DNS/firewall just to pass a release.
                // Only a NATIVE AccessDenied verdict, not timeout or a
                // resolver regression, permits an honest Unsupported.
                bool blockedByHostPolicy = false;
                try
                {
                    using var check = new System.Net.Sockets.TcpClient();
                    using var deadline = new System.Threading.CancellationTokenSource(
                        TimeSpan.FromSeconds(2));
                    await check.ConnectAsync(System.Net.IPAddress.Parse("1.1.1.1"),
                        53, deadline.Token);
                }
                catch (System.Net.Sockets.SocketException ex)
                    when (ex.SocketErrorCode ==
                        System.Net.Sockets.SocketError.AccessDenied)
                {
                    blockedByHostPolicy = true;
                }
                catch (OperationCanceledException) { /* not an access-denied verdict */ }
                catch (System.Net.Sockets.SocketException) { /* not access denied */ }
                if (!blockedByHostPolicy)
                    throw new InvalidOperationException(
                        "DNS benchmark received no resolver responses without confirmed host access denial.");
                LogService.Info("release-smoke",
                    $"DNS_BENCHMARK_SMOKE_UNSUPPORTED reason=host-denies-public-tcp53 " +
                    $"catalog={results.Count} alive=0 resolver-performance-unverified=true");
            }
            else
            {
                if (alive.Any(x => x.AverageMs <= 0 || x.Successful <= 0))
                    throw new InvalidOperationException("DNS benchmark returned invalid latency data.");
                LogService.Info("release-smoke",
                    $"DNS_BENCHMARK_SMOKE_OK total={results.Count} alive={alive.Length} best={alive[0].Name} avgMs={alive[0].AverageMs:0.0}");
            }
        });
    }
}

