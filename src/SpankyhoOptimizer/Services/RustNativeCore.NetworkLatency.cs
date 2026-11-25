using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const int NetworkLatencyAbi = 0x000D5A00;
    private static int _networkLatencyAbi = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct NetworkLatencySummaryNative
    {
        internal double MinMs;
        internal double AvgMs;
        internal double MaxMs;
        internal double JitterMs;
        internal double LossPercent;
    }

    private static bool NetworkLatencyAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_networkLatencyAbi < 0)
                _networkLatencyAbi = Version >= NetworkLatencyAbi ? 1 : 0;
            return _networkLatencyAbi == 1;
        }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_network_latency_summary(
        [In] double[] values, uint count, int sent, out NetworkLatencySummaryNative result);

    internal static bool TryNetworkLatencySummary(
        double[] values, int count, int sent,
        out double minMs, out double avgMs, out double maxMs,
        out double jitterMs, out double lossPercent)
    {
        minMs = avgMs = maxMs = jitterMs = lossPercent = 0;
        if (values is null || count < 0 || count > values.Length || sent <= 0 ||
            count > sent || count > 64 || !NetworkLatencyAvailable)
            return false;
        try
        {
            int result = spanky_network_latency_summary(values, (uint)count, sent, out var native);
            if (result != 1)
                return false;
            minMs = native.MinMs;
            avgMs = native.AvgMs;
            maxMs = native.MaxMs;
            jitterMs = native.JitterMs;
            lossPercent = native.LossPercent;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            _networkLatencyAbi = 0;
            return false;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            _available = false;
            return false;
        }
    }
}
