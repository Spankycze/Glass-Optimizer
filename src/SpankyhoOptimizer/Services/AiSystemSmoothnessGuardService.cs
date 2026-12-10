using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

// Reuses FanAgent's existing tick. Windows-wide memory/CPU pressure, not a fake FPS metric.
public sealed record AiSystemSmoothnessHealth(
    DateTime UpdatedUtc, double CpuLoadPercent, double UsedRamPercent,
    double FreeRamGiB, string State, string Detail, bool GameActive,
    double? DiskBusyPercent = null, double? DiskLatencyMs = null,
    int RecoveryWaitSeconds = 0, double? HottestLogicalProcessorPercent = null,
    string HottestLogicalProcessor = "", int LogicalCorePressureSamples = 0);

public static partial class AiSystemSmoothnessGuardService
{
    private static readonly string StatusPath = Path.Combine(LogService.Root, "ai-system-smoothness.json");
    private static readonly ObservedJsonSnapshotCache<AiSystemSmoothnessHealth> DiskSnapshot = new(StatusPath);
    private static AiSystemSmoothnessHealth? _latest;
    private static DateTime _lastSampleUtc, _lastWrittenUtc;
    private static string _lastState = "";
    private static int _sustainedLogicalCoreSamples;
    private static int _sustainedDiskBusySamples;
    private static int _sustainedDiskLatencySamples;
    private static int _stableNormalSamples;
    private static DateTime _lastPressureUtc = DateTime.MinValue;
    // Don't restart competing A/B/A experiments immediately after a spike.
    // FanAgent samples every 30 seconds: require >=3 quiet readings and
    // 2 minutes of stability after CPU/RAM/disk pressure.
    private static readonly TimeSpan RecoveryCooldown = TimeSpan.FromMinutes(2);

    public static AiSystemSmoothnessHealth? ReadCurrent()
    {
        var value = _latest;
        if (value != null && IsFresh(value.UpdatedUtc, DateTime.UtcNow, TimeSpan.FromMinutes(2)))
            return value;
        try
        {
            value = DiskSnapshot.Read();
            // GUI is a different process: a 6-minute-old snapshot must not
            // masquerade as LIVE CPU/RAM/I/O status. Keep at most 2 minutes.
            return value != null && IsFresh(value.UpdatedUtc, DateTime.UtcNow, TimeSpan.FromMinutes(2))
                ? value : null;
        }
        catch { return null; }
    }

    // Reject future-dated snapshots too: sleep, resume or clock correction must
    // never make an old or invalid reading look indefinitely fresh.
    internal static bool IsFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan limit) =>
        RustNativeCore.TrySmoothnessFresh(updatedUtc, nowUtc, limit, out bool fresh)
            ? fresh
            : ManagedIsFresh(updatedUtc, nowUtc, limit);

    private static bool ManagedIsFresh(DateTime updatedUtc, DateTime nowUtc, TimeSpan limit) =>
        updatedUtc.Kind == DateTimeKind.Utc &&
        nowUtc.Kind == DateTimeKind.Utc &&
        updatedUtc != default && limit >= TimeSpan.Zero &&
        nowUtc >= updatedUtc && nowUtc - updatedUtc <= limit;

    // FanAgent already owns the immutable in-memory sample. Disk snapshots
    // serve GUI/other processes only. Never stat/decode JSON on every agent
    // tick when the current process has no valid sample.
    internal static AiSystemSmoothnessHealth? PreferAgentSnapshot(
        AiSystemSmoothnessHealth? candidate, DateTime utc, TimeSpan maxAge) =>
        candidate != null && IsFresh(candidate.UpdatedUtc, utc, maxAge)
            ? candidate : null;

    internal static AiSystemSmoothnessHealth? ReadAgentSnapshot(DateTime utc) =>
        PreferAgentSnapshot(Volatile.Read(ref _latest), utc,
            TimeSpan.FromMinutes(2));

    // NativeCore owns the pressure thresholds; a missing or unreadable verdict
    // is never treated as safe.
    internal static bool DangerousAfterApplying(AiSystemSmoothnessHealth? smooth, DateTime nowUtc)
    {
        if (smooth is null) return true;
        bool diskBusyPresent = smooth.DiskBusyPercent is double;
        bool diskLatencyPresent = smooth.DiskLatencyMs is double;
        bool peakPresent = smooth.HottestLogicalProcessorPercent is double;
        return !RustNativeCore.TryAiDangerousAfterApplying(
                true, smooth.UpdatedUtc.Ticks, (byte)smooth.UpdatedUtc.Kind,
                smooth.CpuLoadPercent, smooth.UsedRamPercent, smooth.FreeRamGiB, smooth.State,
                diskBusyPresent, smooth.DiskBusyPercent ?? 0,
                diskLatencyPresent, smooth.DiskLatencyMs ?? 0,
                smooth.LogicalCorePressureSamples, peakPresent,
                smooth.HottestLogicalProcessorPercent ?? 0, nowUtc.Ticks, (byte)nowUtc.Kind,
                out bool dangerous) ||
            dangerous;
    }

    // A baseline probe must not compete with a game or with any pressure that
    // forbids a new A/B/A experiment.
    internal static bool CanStartProbeBaseline(AiSystemSmoothnessHealth? smooth, DateTime nowUtc) =>
        smooth is { State: "Normal", GameActive: false } && !DangerousAfterApplying(smooth, nowUtc);

    // A single FanAgent tick must use the SAME immutable CPU/RAM/disk
    // snapshot for its quiet-window decision and maintenance safety gates.
    // Missing, future-dated or stale evidence always denies new mutations.
    internal static bool TrustedQuietExperiment(
        AiSystemSmoothnessHealth? state, DateTime utc,
        int stableNormalSamples, DateTime lastPressureUtc) =>
        state is { State: "Normal", GameActive: false } &&
        // "Normal" is not sufficient if a provider publishes contradictory
        // raw CPU/RAM/disk measurements. Match owned-trial fail-closed guards.
        !DangerousAfterApplying(state, utc) &&
        RecoveryAllowsExperiment(stableNormalSamples, lastPressureUtc, utc);

    internal static bool AllowsBackgroundExperiment(
        AiSystemSmoothnessHealth? currentAgentState, DateTime utc) =>
        TrustedQuietExperiment(currentAgentState, utc,
            _stableNormalSamples, _lastPressureUtc);

    public static bool AllowsBackgroundExperiment()
    {
        DateTime utc = DateTime.UtcNow;
        return AllowsBackgroundExperiment(ReadAgentSnapshot(utc), utc);
    }

    // Samples are nominally 30 seconds apart. Do not accumulate three "stable"
    // samples across long scheduler pauses or clock discontinuities.
    internal static bool IsSampleGapResetRequired(TimeSpan gap) =>
        AiSmoothnessRecoveryPolicy.IsSampleGapResetRequired(gap);

    // Release the PDH query and native buffer when the Agent exits cleanly.
    public static void StopSampling() => AiLogicalCorePdhSampler.Dispose();


}
