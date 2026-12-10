using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public static partial class AiSystemSmoothnessGuardService
{

    private static (bool Handled, DateTime Utc) SampleGuardPhase(double cpuLoadPercent, bool gameActive)
    {
        DateTime utc = DateTime.UtcNow;
        // A total CPU telemetry outage must immediately invalidate stale
        // Normal evidence, even between the existing 30s PDH polls.
        if (!AiCpuLoadSelectionPolicy.IsValid(cpuLoadPercent))
        {
            // Schedule one immediate real sample when valid CPU evidence
            // returns; no extra polls while the provider remains unavailable.
            _lastSampleUtc = default;
            _latest = null;
            _stableNormalSamples = 0;
            _sustainedDiskBusySamples = 0;
            _sustainedDiskLatencySamples = 0;
            _sustainedLogicalCoreSamples = 0;
            _lastPressureUtc = utc;
            if (_lastState != "Unknown" || utc < _lastWrittenUtc ||
                utc - _lastWrittenUtc >= TimeSpan.FromSeconds(90))
                PublishUnavailable(utc, gameActive);
            return (true, utc);
        }
        if (_lastSampleUtc != default)
        {
            TimeSpan gap = utc - _lastSampleUtc;
            if (gap >= TimeSpan.Zero && gap < TimeSpan.FromSeconds(30)) return (true, utc);
            // A sleep/resume or clock correction breaks the continuity of the
            // 30-second samples. Reset quiet and sustained-pressure sequences.
            if (IsSampleGapResetRequired(gap))
            {
                _latest = null;
                _lastState = "";
                _stableNormalSamples = 0;
                _sustainedDiskBusySamples = 0;
                _sustainedDiskLatencySamples = 0;
                _sustainedLogicalCoreSamples = 0;
                _lastPressureUtc = utc;
            }
        }
        return (false, utc);
    }

    private static void SampleProbePhase(double cpuLoadPercent, bool gameActive, DateTime utc)
    {
        _lastSampleUtc = utc;
        try
        {
            if (!AiSystemPerformanceProbe.ReadPhysicalMemory(out ulong totalPhys, out ulong availPhys) ||
                totalPhys == 0 || availPhys > totalPhys)
            {
                // A provider failure must invalidate the previous quiet streak.
                _latest = null;
                _stableNormalSamples = 0;
                _sustainedDiskBusySamples = 0;
                _sustainedDiskLatencySamples = 0;
                _sustainedLogicalCoreSamples = 0;
                _lastPressureUtc = utc;
                PublishUnavailable(utc, gameActive);
                return;
            }
            var logicalCore = AiLogicalCorePdhSampler.TryRead();
            _sustainedLogicalCoreSamples = AiLogicalCorePressurePolicy.NextStreak(
                _sustainedLogicalCoreSamples, logicalCore?.Percent, cpuLoadPercent);
            double freeGiB = availPhys / 1073741824d;
            double usedPercent = 100d * (1 - availPhys / (double)totalPhys);
            // Reuse the existing PDH disk utilization counter, sampled only every
            // 30s from FanAgent. Three consecutive high readings avoid reacting to
            // momentary I/O bursts and fake 'SSD speedup' claims.
            double? diskBusy = null;
            double? diskLatencyMs = null;
            try
            {
                var disk = DiskPdhUsageService.TryReadWithLatency();
                diskBusy = disk.BusyPercent;
                diskLatencyMs = disk.LatencyMs;
            }
            catch { /* Disk counters are optional; CPU/RAM guard still works. */ }
            _sustainedDiskBusySamples = diskBusy is >= 80 and <= 100 && !gameActive
                ? Math.Min(3, _sustainedDiskBusySamples + 1) : 0;
            // 50+ ms for three samples indicates sustained I/O latency; a
            // single storage access spike is normal and not a reason to tune.
            // A disk reporting high average latency without meaningful I/O is
            // not evidence of a real user-facing regression. Require an
            // accompanying busy signal and never count missing PDH values.
            _sustainedDiskLatencySamples = ValidDiskLatencyPressure(
                diskBusy, diskLatencyMs, gameActive)
                ? Math.Min(3, _sustainedDiskLatencySamples + 1) : 0;
            string state = Evaluate(usedPercent, freeGiB, cpuLoadPercent,
                gameActive, diskBusy, _sustainedDiskBusySamples,
                diskLatencyMs, _sustainedDiskLatencySamples,
                _sustainedLogicalCoreSamples);
            UpdateRecoveryState(state, utc);
            string detail = state switch
            {
                "Memory pressure" => "Nízká volná RAM: odkládám nové výkonové experimenty.",
                "CPU pressure" => "Vysoké vytížení CPU: odkládám ladění a chráním odezvu.",
                "Single-core pressure" => $"Opakovaně přetížený logický procesor (aktuálně {logicalCore?.LogicalProcessor}: {logicalCore?.Percent:0}%): odkládám nové experimenty a chráním odezvu.",
                "Disk pressure" => "Dlouhodobě vytížené úložiště: odkládám experimenty pro zachování odezvy.",
                "Disk latency" => "Opakovaná vysoká latence SSD/HDD: odkládám výkonové experimenty.",
                "Gaming" => "Hra aktivní: bez experimentů služeb/úloh/CPU.",
                _ => "Bez zjištěného výrazného tlaku na CPU/RAM."
            };
            _latest = new(utc, Math.Round(cpuLoadPercent, 1),
                Math.Round(usedPercent, 1), Math.Round(freeGiB, 2), state, detail,
                gameActive, diskBusy.HasValue ? Math.Round(diskBusy.Value, 1) : null,
                diskLatencyMs.HasValue ? Math.Round(diskLatencyMs.Value, 1) : null,
                RecoveryRemainingSeconds(utc), logicalCore?.Percent,
                logicalCore?.LogicalProcessor ?? "", _sustainedLogicalCoreSamples);
            // Persist at most once / 90s when state is unchanged so the GUI's
            // separate process gets a current snapshot without writing per tick.
            // Commit the write timestamp only AFTER atomic persistence succeeds.
            if (state == _lastState &&
                utc >= _lastWrittenUtc &&
                utc - _lastWrittenUtc < TimeSpan.FromSeconds(90))
                return;
            Directory.CreateDirectory(LogService.Root);
            AtomicFileService.WriteText(StatusPath, JsonSerializer.Serialize(_latest));
            _lastState = state;
            _lastWrittenUtc = utc;
        }
        catch (Exception ex)
        {
            // A failed provider or persistence step must not leave the previous
            // quiet sample eligible for another autonomous experiment.
            _latest = null;
            _stableNormalSamples = 0;
            _sustainedDiskBusySamples = 0;
            _sustainedDiskLatencySamples = 0;
            _sustainedLogicalCoreSamples = 0;
            _lastPressureUtc = utc;
            PublishUnavailable(utc, gameActive);
            LogService.Error("ai-runtime", "CPU/RAM pressure sample failed", ex);
        }
    }
}

