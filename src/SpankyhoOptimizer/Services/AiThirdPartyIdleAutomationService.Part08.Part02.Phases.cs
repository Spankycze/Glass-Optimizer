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

    private (bool Handled, long Count, long TotalTicks, long MaxTicks, long Leases, long StartupScans, long AppScans, long StartupSkips, long AppInventorySkips, long JournalTicks, long JournalMax, long StartupTicks, long StartupMax, long AppTicks, long AppMax) RecordTickAccumulatePhase(long elapsedTicks)
    {
        if (elapsedTicks < 0) return (true, default, default, default, default, default, default, default, default, default, default, default, default, default, default);
        long count, totalTicks, maxTicks, leases, startupScans, appScans;
        long startupSkips, appInventorySkips;
        long journalTicks, journalMax, startupTicks, startupMax, appTicks, appMax;
        DateTime now = DateTime.UtcNow;
        lock (_perfGate)
        {
            _perfTicks++;
            _perfWallTicks += elapsedTicks;
            _perfMaxTicks = Math.Max(_perfMaxTicks, elapsedTicks);
            bool emitPerfReport = RustNativeCore.TryThirdPartyShouldEmitPerfReport(
                _perfReportAtUtc, now, out bool nativeEmit)
                ? nativeEmit
                : now - _perfReportAtUtc >= TimeSpan.FromMinutes(15);
            if (!emitPerfReport)
                return (true, default, default, default, default, default, default, default, default, default, default, default, default, default, default);
            count = _perfTicks;
            totalTicks = _perfWallTicks;
            maxTicks = _perfMaxTicks;
            _perfTicks = _perfWallTicks = _perfMaxTicks = 0;
            _perfReportAtUtc = now;
            leases = Interlocked.Exchange(ref _perfLeaseAcquired, 0);
            startupScans = Interlocked.Exchange(ref _perfStartupScans, 0);
            appScans = Interlocked.Exchange(ref _perfAppScans, 0);
            startupSkips = Interlocked.Exchange(ref _perfStartupSkips, 0);
            appInventorySkips = Interlocked.Exchange(ref _perfAppInventorySkips, 0);
            journalTicks = Interlocked.Exchange(ref _perfJournalLoadTicks, 0);
            journalMax = Interlocked.Exchange(ref _perfJournalLoadMaxTicks, 0);
            startupTicks = Interlocked.Exchange(ref _perfStartupLoadTicks, 0);
            startupMax = Interlocked.Exchange(ref _perfStartupLoadMaxTicks, 0);
            appTicks = Interlocked.Exchange(ref _perfAppLoadTicks, 0);
            appMax = Interlocked.Exchange(ref _perfAppLoadMaxTicks, 0);
        }
        return (false, count, totalTicks, maxTicks, leases, startupScans, appScans, startupSkips, appInventorySkips, journalTicks, journalMax, startupTicks, startupMax, appTicks, appMax);
    }

    private void RecordTickReportPhase(long count, long totalTicks, long maxTicks, long leases, long startupScans, long appScans, long startupSkips, long appInventorySkips, long journalTicks, long journalMax, long startupTicks, long startupMax, long appTicks, long appMax)
    {
        // One native process snapshot per reporting interval, not per tick.
        // CPU is process-cumulative CPU time, NOT causal optimisation gain.
        try
        {
            using var process = Process.GetCurrentProcess();
            double cpuTotalSec = process.TotalProcessorTime.TotalSeconds;
            double cpuDeltaSec, cpuAllCoresPct;
            long cpuClock = Stopwatch.GetTimestamp();
            lock (_perfGate)
            {
                double elapsedSec = MonotonicElapsedSeconds(
                    _perfLastCpuClockTicks, cpuClock);
                var interval = CpuIntervalUsage(
                    _perfLastCpuTotalSec, cpuTotalSec, elapsedSec,
                    Environment.ProcessorCount);
                cpuDeltaSec = interval.DeltaSec;
                cpuAllCoresPct = interval.AllCoresPct;
                _perfLastCpuTotalSec = cpuTotalSec;
                _perfLastCpuClockTicks = cpuClock;
            }
            // ai-system's high-frequency module INFO is intentionally
            // disabled in normal operation. This single 15-minute summary
            // must instead use the ordinary always-on, bounded async log.
            LogService.Info(
                $"AI_APP_IDLE_RUNTIME_PERF pid={process.Id} ticks={count} " +
                $"avgMs={PerfNumber(ElapsedMilliseconds(totalTicks) / Math.Max(1, count))} " +
                $"maxMs={PerfNumber(ElapsedMilliseconds(maxTicks))} " +
                $"leaseAcquired={leases} startupScans={startupScans} " +
                $"appScans={appScans} appSkipped={appInventorySkips} startupSkipped={startupSkips} " +
                $"journalAvgMs={PhaseAverageOrNa(journalTicks, leases)} " +
                $"journalMaxMs={PhaseMaximumOrNa(journalMax, leases)} " +
                $"startupAvgMs={PhaseAverageOrNa(startupTicks, startupScans)} " +
                $"startupMaxMs={PhaseMaximumOrNa(startupMax, startupScans)} " +
                $"appInventoryAvgMs={PhaseAverageOrNa(appTicks, appScans)} " +
                $"appInventoryMaxMs={PhaseMaximumOrNa(appMax, appScans)} " +
                $"cpuTotalSec={PerfNumber(cpuTotalSec, "0.0")} " +
                $"cpuIntervalSec={PerfNumberOrNa(cpuDeltaSec)} " +
                $"cpuAvgAllCoresPct={PerfNumberOrNa(cpuAllCoresPct)} " +
                $"logicalProcessors={Environment.ProcessorCount} " +
                $"workingSetMiB={PerfNumber(process.WorkingSet64 / 1048576.0, "0.0")} " +
                $"privateMiB={PerfNumber(process.PrivateMemorySize64 / 1048576.0, "0.0")} " +
                $"handles={process.HandleCount} threads={process.Threads.Count} " +
                "causalBenefitUnverified=true");
        }
        catch (Exception)
        {
            try
            {
                LogService.Info(
                    $"AI_APP_IDLE_RUNTIME_PERF ticks={count} " +
                    $"avgMs={PerfNumber(ElapsedMilliseconds(totalTicks) / Math.Max(1, count))} " +
                    $"maxMs={PerfNumber(ElapsedMilliseconds(maxTicks))} " +
                    $"leaseAcquired={leases} startupScans={startupScans} " +
                    $"appScans={appScans} appSkipped={appInventorySkips} startupSkipped={startupSkips} " +
                    $"journalAvgMs={PhaseAverageOrNa(journalTicks, leases)} " +
                    $"journalMaxMs={PhaseMaximumOrNa(journalMax, leases)} " +
                    $"startupAvgMs={PhaseAverageOrNa(startupTicks, startupScans)} " +
                    $"startupMaxMs={PhaseMaximumOrNa(startupMax, startupScans)} " +
                    $"appInventoryAvgMs={PhaseAverageOrNa(appTicks, appScans)} " +
                    $"appInventoryMaxMs={PhaseMaximumOrNa(appMax, appScans)} " +
                    "nativeProcessMetricsUnavailable=true");
            }
            catch { /* Measurement must never block normal AI recovery. */ }
        }
    }
}

