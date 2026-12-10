using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class BufferbloatDiagnosticService
{

    private static async Task<Phase> SampleAsyncPhase(string phase, Func<bool> trafficActive,
        CancellationToken token)
    {
        var readings = new List<double>(12);
        int sent = 0;
        int during = 0;
        using var ping = new Ping();
        for (int i = 0; i < 12; i++)
        {
            token.ThrowIfCancellationRequested();
            sent++;
            bool active = trafficActive();
            try
            {
                var reply = await ping.SendPingAsync(PingHost, 800)
                    .WaitAsync(token).ConfigureAwait(false);
                if (reply.Status == IPStatus.Success)
                {
                    readings.Add(reply.RoundtripTime);
                    if (active && trafficActive()) during++;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is PingException or InvalidOperationException or Win32Exception)
            { /* Missing ICMP evidence is inconclusive, not zero latency. */ }
            if (i != 11) await Task.Delay(125, token).ConfigureAwait(false);
        }
        if (readings.Count == 0) return new Phase(phase, sent, 0, 0, 0, 0, 0, during);
        double[] rawSamples = readings.ToArray();
        if (RustNativeCore.TryComputeBufferbloatPhaseStats(
                rawSamples, rawSamples.Length,
                out double avgMs, out double p95Ms, out double jitterMs))
            return new Phase(phase, sent, readings.Count, avgMs, p95Ms, jitterMs, 0, during);
        var sorted = rawSamples.OrderBy(x => x).ToArray();
        double jitter = 0;
        for (int i = 1; i < rawSamples.Length; i++)
            jitter += Math.Abs(rawSamples[i] - rawSamples[i - 1]);
        if (rawSamples.Length > 1) jitter /= rawSamples.Length - 1;
        return new Phase(phase, sent, rawSamples.Length, rawSamples.Average(),
            sorted[(int)Math.Ceiling(.95 * sorted.Length) - 1], jitter, 0, during);
    }
}

