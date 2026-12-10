using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class NetworkDiagnosticsService
{
    private static async Task<(bool Success, uint RoundTripMs)> MeasureSampleAsync(
        string target, CancellationToken token)
    {
        // Keep the measurement permits until the dispatched ping actually settles.
        // Cancelling only a WaitAsync released them while IcmpSendEcho still ran,
        // allowing supposedly exclusive benchmarks to overlap on the wire.
        bool nativeSuccess = false;
        uint nativeRoundTripMs = 0;
        bool native = await Task.Run(() => RustNativeCore.TryIcmpEcho(
            target, 500, out nativeSuccess, out nativeRoundTripMs), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (native) return (nativeSuccess, nativeRoundTripMs);

        using var ping = new Ping();
        var reply = await ping.SendPingAsync(target, 500).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return (reply.Status == IPStatus.Success, (uint)reply.RoundtripTime);
    }

    // Deterministic contract test over loopback only: no external packets,
    // configuration changes, privilege escalation or persistent state changes.
    internal static async Task VerifyCacheReadOnlyAsync(CancellationToken token)
    {
        const string loopback = "127.0.0.1";
        Invalidate();
        await VerifyCacheReadOnlyAsyncPhase(token, loopback);
    }

    // Measures two independent read-only loopback probes. The former global
    // gate serialized these distinct keys. The test records wall time without
    // a brittle performance threshold on a potentially busy Windows host.
    internal static async Task MeasureIndependentConcurrencySmokeAsync(CancellationToken token)
    {
        Invalidate();
        try
        {
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            TimeSpan cpuBefore = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuBefore)
                ? nativeCpuBefore
                : process.TotalProcessorTime;
            long allocatedBefore = GC.GetTotalAllocatedBytes(precise: false);
            var sw = Stopwatch.StartNew();
            var left = MeasureAsync("127.0.0.1", samples: 5, token: token, intervalMs: 90);
            var right = MeasureAsync("127.0.0.1", samples: 6, token: token, intervalMs: 90);
            var result = await Task.WhenAll(left, right).ConfigureAwait(false);
            sw.Stop();
            process.Refresh();
            TimeSpan cpuAfter = RustNativeCore.TryReadCurrentProcessCpuTime(out TimeSpan nativeCpuAfter)
                ? nativeCpuAfter
                : process.TotalProcessorTime;
            double workingSetMiB = RustNativeCore.TryReadCurrentProcessWorkingSet(out long nativeWorkingSet)
                ? nativeWorkingSet / 1048576d
                : process.WorkingSet64 / 1048576d;
            if (result[0].Sent != 5 || result[1].Sent != 6 ||
                ReferenceEquals(result[0], result[1]))
                throw new InvalidOperationException("Independent network measurements were mixed.");
            LogService.Info("performance",
                $"NETWORK_PARALLEL_SMOKE_OK wallMs={sw.Elapsed.TotalMilliseconds:F2}" +
                $" cpuMs={(cpuAfter - cpuBefore).TotalMilliseconds:F2}" +
                $" allocatedKB={(GC.GetTotalAllocatedBytes(false) - allocatedBefore) / 1024}" +
                $" wsMB={workingSetMiB:F2}" +
                $" samples=5+6 pacingMs=90 loopback=true writes=false");

            // A longer tuning-style benchmark must own both permits, so
            // a simultaneous short dashboard probe cannot skew its samples.
            Invalidate();
            var tuning = MeasureAsync("127.0.0.1", samples: 10, token: token, intervalMs: 25);
            var dashboard = MeasureAsync("127.0.0.1", samples: 3, token: token, intervalMs: 0);
            if (!ReferenceEquals(await Task.WhenAny(tuning, dashboard).ConfigureAwait(false), tuning))
                throw new InvalidOperationException("Short network probe overlapped exclusive benchmark.");
            await Task.WhenAll(tuning, dashboard).ConfigureAwait(false);

            // Two exclusive benchmark contenders must never each hold one
            // permit indefinitely, and cancellation cannot leak permits.
            Invalidate();
            var owner = MeasureAsync("127.0.0.1", samples: 10, token: token, intervalMs: 15);
            using (var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var queued = MeasureAsync("127.0.0.1", samples: 11,
                    token: cancelled.Token, intervalMs: 15);
                cancelled.Cancel();
                bool cancelledAsExpected = false;
                try { _ = await queued.ConfigureAwait(false); }
                catch (OperationCanceledException) { cancelledAsExpected = true; }
                if (!cancelledAsExpected)
                    throw new InvalidOperationException("Queued benchmark ignored cancellation.");
            }
            _ = await owner.ConfigureAwait(false);
            _ = await MeasureAsync("127.0.0.1", samples: 11,
                token: token, intervalMs: 0).ConfigureAwait(false);
            lock (CacheLock)
            {
                if (KeyGates.Count != 0)
                    throw new InvalidOperationException("Exclusive network benchmark leaked key gates.");
            }
            LogService.Info("network", "NETWORK_EXCLUSIVE_SMOKE_OK isolated=true cancellation=true permitsReleased=true");
        }
        finally { Invalidate(); }
    }

    public static Task<string> GetAdvancedAsync(CancellationToken token = default)
    {
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var nativeAdapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
            if (nativeAdapters == null) return "Síťová rozhraní nejsou dostupná.";
            var lines = nativeAdapters.Where(n => n.Status == 1)
                .Select(n => $"{n.Name} • {(NetworkInterfaceType)n.Type} • {n.Speed / 1_000_000} Mb/s • {OperationalStatus.Up}");
            string text = string.Join(Environment.NewLine, lines);
            return string.IsNullOrWhiteSpace(text)
                ? "Žádné aktivní síťové rozhraní."
                : text;
        }, token);
    }

    public static void Invalidate()
    {
        lock (CacheLock) { _generation++; Cache.Clear(); }
    }
}