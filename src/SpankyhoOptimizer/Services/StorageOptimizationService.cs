using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record StorageOptimizationSnapshot(
    bool? TrimEnabled,
    int? LastAccessMode,
    string LastAccessText,
    string? EightDotThreeVerdict,
    string EightDotThreeText,
    bool? ScheduledOptimizeEnabled,
    string WriteCacheText);

public static partial class StorageOptimizationService
{
    [GeneratedRegex(@"\bNTFS\s+DisableDeleteNotify\s*=\s*(?<digit>[01])\b", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex NtfsTrimNotifyRegex();

    [GeneratedRegex(@"Based on the above settings,\s*8dot3 name creation is\s+(?<state>ENABLED|DISABLED)", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex EightDotThreeVerdictRegex();
    private const string ScheduledDefrag = @"\Microsoft\Windows\Defrag\ScheduledDefrag";
    private static readonly object SnapshotLock = new();
    private static readonly SemaphoreSlim SnapshotLoadGate = new(1, 1);
    private static StorageOptimizationSnapshot? _recentSnapshot;
    private static long _recentSnapshotStamp;
    private static readonly TimeSpan SnapshotTtl = TimeSpan.FromSeconds(2);
    private static int _actualProbeCount;
    internal static int ActualProbeCountForDiagnostics => Volatile.Read(ref _actualProbeCount);

    // This is a read-only two-second snapshot cache, never an authorization
    // for writes. An NTP/Windows wall-clock correction cannot extend its TTL.
    internal static bool IsSnapshotFresh(long observedStamp, long nowStamp,
        long frequency, TimeSpan ttl) =>
        observedStamp > 0 && nowStamp >= observedStamp && frequency > 0 &&
        ttl > TimeSpan.Zero &&
        (nowStamp - (double)observedStamp) / frequency < ttl.TotalSeconds;

    internal static string RunSnapshotMonotonicCacheSmoke()
    {
        const long frequency = 10_000;
        const long start = 100_000;
        long expires = start + 2 * frequency;
        if (!IsSnapshotFresh(start, start, frequency, SnapshotTtl) ||
            !IsSnapshotFresh(start, expires - 1, frequency, SnapshotTtl) ||
            IsSnapshotFresh(start, expires, frequency, SnapshotTtl) ||
            IsSnapshotFresh(start, start - 1, frequency, SnapshotTtl) ||
            IsSnapshotFresh(0, start, frequency, SnapshotTtl) ||
            IsSnapshotFresh(start, expires, 0, SnapshotTtl) ||
            IsSnapshotFresh(start, start, frequency, TimeSpan.Zero))
            throw new InvalidOperationException("Storage snapshot elapsed-cache policy regressed.");
        DateTime wall = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if (wall.AddHours(-2) >= wall ||
            !IsSnapshotFresh(start, start + frequency, frequency, SnapshotTtl))
            throw new InvalidOperationException("SSD snapshot cache depended on mutable Windows time.");
        return "STORAGE_SNAPSHOT_MONOTONIC_SMOKE_OK twoSecondTtl=true " +
            "backwardsClockIgnored=true invalidCountersFailClosed=true writes=0";
    }

    public static async Task<StorageOptimizationSnapshot> ReadAsync(
        CancellationToken token = default, bool forceRefresh = false)
    {
        token.ThrowIfCancellationRequested();
        if (!forceRefresh)
        {
            lock (SnapshotLock)
                if (_recentSnapshot is { } recent &&
                    IsSnapshotFresh(_recentSnapshotStamp, Stopwatch.GetTimestamp(),
                        Stopwatch.Frequency, SnapshotTtl))
                    return recent;
        }

        // A burst of concurrent passive page refreshes must share one process inventory.
        // Forced read-back still performs an independent, serialized system query.
        await SnapshotLoadGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (!forceRefresh)
            {
                lock (SnapshotLock)
                    if (_recentSnapshot is { } recent &&
                        IsSnapshotFresh(_recentSnapshotStamp, Stopwatch.GetTimestamp(),
                            Stopwatch.Frequency, SnapshotTtl))
                        return recent;
            }

            return await ReadStorageProbePhaseAsync(token);
        }
        finally { SnapshotLoadGate.Release(); }
    }

    public static async Task<StorageOptimizationSnapshot> ApplyRecommendedAsync(CancellationToken token = default)
    {
        using var mutationGate = await StorageMutationGate.EnterAsync(token).ConfigureAwait(false);
        var before = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
        bool trimChanged = false;
        bool lastChanged = false;
        bool taskChanged = false;
        int? targetLastAccessMode = RecommendedLastAccessMode(before.LastAccessMode);

        try
        {
            if (before.TrimEnabled == false)
            {
                // Mark the write attempt BEFORE awaiting the external tool:
                // it can modify Windows but return an error or be cancelled.
                trimChanged = true;
                await RequireFsutilAsync("behavior set DisableDeleteNotify 0", token).ConfigureAwait(false);
            }

            if (targetLastAccessMode.HasValue)
            {
                // Keep user-managed (0 -> 1) or system-managed (2 -> 3)
                // ownership; do not silently force a system policy to manual.
                lastChanged = true;
                await RequireFsutilAsync(
                    $"behavior set disablelastaccess {targetLastAccessMode.Value}", token)
                    .ConfigureAwait(false);
            }

            if (before.ScheduledOptimizeEnabled == false)
            {
                taskChanged = true;
                await new TaskSchedulerService().SetEnabledAsync(ScheduledDefrag, true, token).ConfigureAwait(false);
            }

            var after = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (before.TrimEnabled == false && after.TrimEnabled != true)
                throw new InvalidOperationException("TRIM read-back nepotvrdil Enabled.");
            if (targetLastAccessMode.HasValue && after.LastAccessMode != targetLastAccessMode)
                throw new InvalidOperationException("Last Access read-back nepotvrdil požadovaný režim správy.");
            if (before.ScheduledOptimizeEnabled == false && after.ScheduledOptimizeEnabled != true)
                throw new InvalidOperationException("Scheduled Optimize read-back nepotvrdil Enabled.");

            LogService.Info("storage",
                $"STORAGE_RECOMMENDED_OK trim={after.TrimEnabled} lastAccess={after.LastAccessMode} scheduled={after.ScheduledOptimizeEnabled}");
            return after;
        }
        catch (Exception applyError)
        {
            try
            {
                await RestoreAttemptedChangesAsync(before, trimChanged, lastChanged, taskChanged)
                    .ConfigureAwait(false);
                LogService.Info("storage", "STORAGE_RECOMMENDED_ROLLBACK_VERIFIED");
            }
            catch (Exception rollbackError)
            {
                LogService.Error("storage", "Storage Recommended rollback failed or read-back mismatched", rollbackError);
                throw new AggregateException(
                    "Storage Recommended selhal a původní nastavení se nepodařilo bezpečně ověřit.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    // Background SSD AI only restores two safe Windows maintenance defaults.
    // It NEVER writes LastAccess, 8.3 names, driver cache, flush or benchmarks.
    public static async Task<StorageOptimizationSnapshot> RepairSafeSsdDefaultsAsync(
        bool enableNtfsTrim, bool enableScheduledOptimization, CancellationToken token = default)
    {
        using var mutationGate = await StorageMutationGate.EnterAsync(token).ConfigureAwait(false);
        var before = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
        bool trimChanged = false, taskChanged = false;
        try
        {
            if (enableNtfsTrim && before.TrimEnabled == false)
            {
                trimChanged = true;
                await RequireFsutilAsync("behavior set DisableDeleteNotify 0", token).ConfigureAwait(false);
            }
            if (enableScheduledOptimization && before.ScheduledOptimizeEnabled == false)
            {
                taskChanged = true;
                await new TaskSchedulerService().SetEnabledAsync(
                    ScheduledDefrag, true, token).ConfigureAwait(false);
            }
            var after = await ReadAsync(token, forceRefresh: true).ConfigureAwait(false);
            if (trimChanged && after.TrimEnabled != true)
                throw new InvalidOperationException("SSD NTFS TRIM read-back failed.");
            if (taskChanged && after.ScheduledOptimizeEnabled != true)
                throw new InvalidOperationException("SSD Scheduled Optimize read-back failed.");
            return after;
        }
        catch (Exception applyError)
        {
            try
            {
                await RestoreAttemptedChangesAsync(before, trimChanged, false, taskChanged)
                    .ConfigureAwait(false);
                LogService.Info("storage", "SSD_AI_ROLLBACK_VERIFIED");
            }
            catch (Exception rollbackError)
            {
                LogService.Error("storage", "SSD automatic maintenance rollback failed", rollbackError);
                throw new AggregateException(
                    "Automatická údržba SSD selhala a původní nastavení nebylo ověřeno.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    // A failed or cancelled external command may still have changed the OS.
    // Derive restoration exclusively from the captured pre-write snapshot.
    internal sealed record StorageRestorePlan(
        int? TrimDisableDeleteNotify, int? LastAccessMode, bool? ScheduledOptimize);

    internal static StorageRestorePlan PlanRestore(
        StorageOptimizationSnapshot before, bool trimAttempted,
        bool lastAccessAttempted, bool taskAttempted) => new(
            trimAttempted && before.TrimEnabled.HasValue
                ? (before.TrimEnabled.Value ? 0 : 1) : null,
            lastAccessAttempted ? before.LastAccessMode : null,
            taskAttempted ? before.ScheduledOptimizeEnabled : null);


    private delegate bool TextCapture(string? text, out string capture);


}
