using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public static partial class AiSystemSmoothnessGuardService
{
    public static void SampleIfDue(double cpuLoadPercent, bool gameActive)
    {
        var (guardHandled, utc) = SampleGuardPhase(cpuLoadPercent, gameActive);
        if (guardHandled) return;
        SampleProbePhase(cpuLoadPercent, gameActive, utc);
    }

    // Publish an explicit unavailable state so a separate GUI cannot keep
    // presenting the previously persisted Normal snapshot after a failure.
    // Failure path only; normal sampling remains on the existing 90s cadence.
    private static void PublishUnavailable(DateTime utc, bool gameActive)
    {
        var unavailable = new AiSystemSmoothnessHealth(
            utc, 0, 0, 0, "Unknown",
            "Měření výkonu není dostupné. AI ladění je dočasně pozastaveno.",
            gameActive);
        _latest = unavailable;
        try
        {
            Directory.CreateDirectory(LogService.Root);
            AtomicFileService.WriteText(StatusPath, JsonSerializer.Serialize(unavailable));
            _lastState = "Unknown";
            _lastWrittenUtc = utc;
        }
        catch { /* Never replace the original failure with a persistence error. */ }
    }

    internal static bool ValidDiskLatencyPressure(double? busy, double? latencyMs, bool game) =>
        AiSmoothnessPressurePolicy.ValidDiskLatencyPressure(busy, latencyMs, game);

    private static int RecoveryRemainingSeconds(DateTime now) =>
        AiSmoothnessRecoveryPolicy.RecoveryRemainingSeconds(
            _stableNormalSamples, _lastPressureUtc, now, RecoveryCooldown);

    private static void UpdateRecoveryState(string state, DateTime utc)
    {
        if (state == "Normal")
        {
            _stableNormalSamples = Math.Min(3, _stableNormalSamples + 1);
            return;
        }
        _stableNormalSamples = 0;
        // Unreliable samples are a pause too. Require a fresh quiet window after
        // telemetry failure rather than treating missing data as recovery.
        _lastPressureUtc = utc;
    }

    internal static bool RecoveryAllowsExperiment(int quietSamples, DateTime lastPressure,
        DateTime now) =>
        AiSmoothnessRecoveryPolicy.RecoveryAllowsExperiment(
            quietSamples, lastPressure, now, RecoveryCooldown);

    // Deliberate thresholds: low free RAM OR very high occupancy prevents experiment,
    // independently from CPU load. A game is not an acceptable A/B/A test environment.
    internal static string Evaluate(double usedRamPercent, double freeGiB, double cpu,
        bool game, double? diskBusy = null, int sustainedDiskBusySamples = 0,
        double? diskLatencyMs = null, int sustainedDiskLatencySamples = 0,
        int sustainedLogicalCoreSamples = 0) =>
        AiSmoothnessPressurePolicy.Evaluate(usedRamPercent, freeGiB, cpu, game,
            diskBusy, sustainedDiskBusySamples, diskLatencyMs,
            sustainedDiskLatencySamples, sustainedLogicalCoreSamples);

    internal static string RunOfflineSmoke()
    {
        if (Evaluate(40, 10, 15, false) != "Normal" ||
            Evaluate(94, 0.8, 15, false) != "Memory pressure" ||
            Evaluate(70, 8, 80, false) != "CPU pressure" ||
            Evaluate(30, 14, 10, true) != "Gaming" ||
            Evaluate(96.4, 0.57, 33.4, true) != "Memory pressure" ||
            Evaluate(70, 8, 80, true) != "CPU pressure" ||
            Evaluate(double.NaN, 1, 10, true) != "Unknown" ||
            Evaluate(30, 14, 10, true, 98, 3, 65, 3) != "Gaming" ||
            Evaluate(double.NaN, 1, 10, false) != "Unknown" ||
            Evaluate(40, 10, 15, false, 95, 1) != "Normal" ||
            Evaluate(40, 10, 15, false, 95, 3) != "Disk pressure" ||
            Evaluate(40, 10, 15, false, 101, 3) != "Normal" ||
            Evaluate(40, 10, 15, false, 10, 0, 85, 1) != "Normal" ||
            Evaluate(40, 10, 15, false, 10, 0, 85, 3) != "Disk latency" ||
            Evaluate(40, 10, 15, false, 0, 0, 85, 3) != "Normal" ||
            Evaluate(40, 10, 15, false, null, 0, 85, 3) != "Normal" ||
            ValidDiskLatencyPressure(0, 85, false) ||
            ValidDiskLatencyPressure(null, 85, false) ||
            !ValidDiskLatencyPressure(10, 85, false) ||
            RecoveryAllowsExperiment(1, DateTime.MinValue, DateTime.UtcNow) ||
            RecoveryAllowsExperiment(3, DateTime.UtcNow, DateTime.UtcNow) ||
            !RecoveryAllowsExperiment(3, DateTime.UtcNow.AddMinutes(-3), DateTime.UtcNow) ||
            RecoveryAllowsExperiment(3, DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow) ||
            IsFresh(DateTime.UtcNow.AddMinutes(1), DateTime.UtcNow, TimeSpan.FromMinutes(6)) ||
            IsFresh(DateTime.UtcNow.AddMinutes(-7), DateTime.UtcNow, TimeSpan.FromMinutes(2)) ||
            IsFresh(DateTime.UtcNow.AddMinutes(-3), DateTime.UtcNow, TimeSpan.FromMinutes(2)) ||
            !IsSampleGapResetRequired(TimeSpan.FromMinutes(3)) ||
            IsSampleGapResetRequired(TimeSpan.FromSeconds(30)) ||
            !IsSampleGapResetRequired(TimeSpan.FromSeconds(76)) ||
            IsSampleGapResetRequired(TimeSpan.FromSeconds(75)))
            throw new InvalidOperationException("AI smoothness pressure policy regression.");
        return "AI_SMOOTHNESS_POLICY_OK normal=1 memory=1 cpu=1 gaming=1 unknown=1 disk=stable-only";
    }
}
