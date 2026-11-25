using System;

namespace SpankyhoOptimizer.Services;

internal readonly record struct NetworkLatencySummary(
    double MinMs, double AvgMs, double MaxMs, double JitterMs, double LossPercent);

internal static class NetworkLatencySummaryPolicy
{
    internal static NetworkLatencySummary Summarize(double[] values, int count, int sent) =>
        RustNativeCore.TryNetworkLatencySummary(
            values, count, sent, out double minMs, out double avgMs, out double maxMs,
            out double jitterMs, out double lossPercent)
            ? new NetworkLatencySummary(minMs, avgMs, maxMs, jitterMs, lossPercent)
            : ManagedSummarize(values, count, sent);

    internal static NetworkLatencySummary ManagedSummarize(double[] values, int count, int sent)
    {
        if (count == 0)
            return new NetworkLatencySummary(0, 0, 0, 0, 100);

        double minMs = values[0];
        double maxMs = values[0];
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            double value = values[i];
            if (CompareDoubles(value, minMs) < 0)
                minMs = value;
            if (CompareDoubles(value, maxMs) > 0)
                maxMs = value;
            sum += value;
        }

        double jitterSum = 0;
        for (int i = 1; i < count; i++)
            jitterSum += Math.Abs(values[i] - values[i - 1]);

        return new NetworkLatencySummary(
            minMs, sum / count, maxMs, count > 1 ? jitterSum / (count - 1) : 0,
            100.0 * (sent - count) / sent);
    }

    private static int CompareDoubles(double left, double right)
    {
        if (double.IsNaN(left))
            return double.IsNaN(right) ? 0 : -1;
        if (double.IsNaN(right))
            return 1;
        return left < right ? -1 : left > right ? 1 : 0;
    }
}
