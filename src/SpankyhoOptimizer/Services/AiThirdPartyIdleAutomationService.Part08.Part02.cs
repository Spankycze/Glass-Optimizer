using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    internal static bool RunPhaseTimingSmoke()
    {
        long total = 0, maximum = 0;
        RecordPhaseTicks(ref total, ref maximum, -1);
        RecordPhaseTicks(ref total, ref maximum, 100);
        RecordPhaseTicks(ref total, ref maximum, 50);
        RecordPhaseTicks(ref total, ref maximum, 250);
        RecordPhaseTicks(ref total, ref maximum, 10);
        var usage = CpuIntervalUsage(12, 14, 100, 8);
        return total == 410 && maximum == 250 &&
            Math.Abs(ElapsedMilliseconds(Stopwatch.Frequency) - 1000) < 0.000001 &&
            Math.Abs(usage.DeltaSec - 2) < 0.000001 &&
            Math.Abs(usage.AllCoresPct - 0.25) < 0.000001 &&
            double.IsNaN(CpuIntervalUsage(double.NaN, 14, 100, 8).DeltaSec) &&
            double.IsNaN(CpuIntervalUsage(14, 12, 100, 8).AllCoresPct) &&
            double.IsNaN(CpuIntervalUsage(12, 14, 0, 8).DeltaSec) &&
            double.IsNaN(CpuIntervalUsage(12, 14, 100, 0).DeltaSec);
    }

    // Performance logs use invariant numeric tokens even when the machine
    // runs with a Czech decimal comma. One log per 15min, no hot-path cost.
    private static string PerfNumber(double value, string format = "0.000") =>
        value.ToString(format, CultureInfo.InvariantCulture);

    private static string PerfNumberOrNa(double value) =>
        double.IsFinite(value) ? PerfNumber(value) : "na";

    // A phase that did NOT run in this reporting interval is unavailable,
    // not a fabricated zero-millisecond measurement.
    private static string PhaseAverageOrNa(long totalTicks, long count) =>
        count > 0 ? PerfNumber(ElapsedMilliseconds(totalTicks) / count) : "na";

    private static string PhaseMaximumOrNa(long maxTicks, long count) =>
        count > 0 ? PerfNumber(ElapsedMilliseconds(maxTicks)) : "na";

    private static double MonotonicElapsedSeconds(long previous, long current) =>
        previous > 0 && current > previous
            ? (double)(current - previous) / Stopwatch.Frequency
            : double.NaN;

    internal static bool RunTelemetryCultureSmoke() =>
        PerfNumber(1.25) == "1.250" &&
        PerfNumber(1.26, "0.0") == "1.3" &&
        PerfNumberOrNa(double.NaN) == "na" &&
        PerfNumberOrNa(double.PositiveInfinity) == "na" &&
        PhaseAverageOrNa(0, 0) == "na" &&
        PhaseMaximumOrNa(0, 0) == "na" &&
        PhaseAverageOrNa(Stopwatch.Frequency, 2) == "500.000" &&
        PhaseMaximumOrNa(Stopwatch.Frequency, 1) == "1000.000" &&
        double.IsNaN(MonotonicElapsedSeconds(0, Stopwatch.Frequency)) &&
        double.IsNaN(MonotonicElapsedSeconds(100, 99)) &&
        Math.Abs(MonotonicElapsedSeconds(
            Stopwatch.Frequency, Stopwatch.Frequency * 3) - 2) < 1e-7 &&
        double.IsFinite(ElapsedMilliseconds(Stopwatch.Frequency));

    private void RecordTickPerformance(long elapsedTicks)
    {
        // This is OBSERVABILITY, never part of a recovery transaction.
        // Even logger or process metric failures must not mask the original
        // exception/cancellation from TickCoreAsync's finally block.
        try { RecordTickPerformanceCore(elapsedTicks); }
        catch { /* Preserve the original AI outcome without noisy retries. */ }
    }

    private void RecordTickPerformanceCore(long elapsedTicks)
    {
        var acc = RecordTickAccumulatePhase(elapsedTicks);
        if (acc.Handled) return;
        RecordTickReportPhase(acc.Count, acc.TotalTicks, acc.MaxTicks, acc.Leases, acc.StartupScans, acc.AppScans, acc.StartupSkips, acc.AppInventorySkips, acc.JournalTicks, acc.JournalMax, acc.StartupTicks, acc.StartupMax, acc.AppTicks, acc.AppMax);
    }
}
