using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{
    internal static bool IsCachedProbeFresh(
        DateTime expiresUtc, DateTime nowUtc, TimeSpan maxLifetime)
    {
        if (RustNativeCore.TryAiResourceIsCachedProbeFresh(
                expiresUtc, nowUtc, maxLifetime, out bool fresh))
            return fresh;
        TimeSpan remaining = expiresUtc - nowUtc;
        return maxLifetime > TimeSpan.Zero &&
            remaining > TimeSpan.Zero && remaining <= maxLifetime;
    }

    internal static bool ShouldRunDeepScan(
        ref DateTime lastScanUtc,
        DateTime nowUtc,
        TimeSpan interval)
    {
        bool shouldRun = RustNativeCore.TryAiResourceShouldRunDeepScan(
            lastScanUtc, nowUtc, interval, out bool nativeShouldRun)
            ? nativeShouldRun
            : !IsWithinRecentInterval(lastScanUtc, nowUtc, interval);
        if (!shouldRun)
            return false;
        lastScanUtc = nowUtc;
        return true;
    }

    private static TimeSpan AdaptiveScanInterval(TimeSpan baseInterval, double lastScanMs)
    {
        if (RustNativeCore.TryAiResourceAdaptiveScanInterval(
                baseInterval, lastScanMs, out TimeSpan nativeScaled))
            return nativeScaled;
        double multiplier = lastScanMs >= 100 ? 3d : lastScanMs >= 50 ? 2d : 1d;
        return TimeSpan.FromTicks((long)(baseInterval.Ticks * multiplier));
    }

    private AiSystemRuntimeItemState GetState(string kind, string id)
    {
        string key = Key(kind, id);
        if (_items.TryGetValue(key, out var state))
            return state;
        state = new AiSystemRuntimeItemState(
            kind, id, false, false, string.Empty, null, null, null, null, false, 0, "none");
        _items[key] = state;
        return state;
    }

    private void SetBlocked(string kind, string id, string reason)
    {
        var state = GetState(kind, id);
        if (state.ObservationSinceUtc == null &&
            string.Equals(state.BlockedReason, reason, StringComparison.Ordinal))
            return;

        _items[Key(kind, id)] = state with
        {
            BlockedReason = reason,
            ObservationSinceUtc = null,
            DriverObservationLastUtc = null
        };
    }

    private void ResetObservation(string kind, string id)
    {
        var state = GetState(kind, id);
        if (state.ObservationSinceUtc == null && string.IsNullOrEmpty(state.BlockedReason))
            return;
        _items[Key(kind, id)] = state with
        {
            ObservationSinceUtc = null,
            DriverObservationLastUtc = null,
            BlockedReason = string.Empty
        };
    }

    private void LoadItems()
    {
        LoadItemsPhase();
    }

    private static void AppendAction(string kind, string id, string action, string reason)
    {
        lock (ActionHistoryGate)
        {
            try
            {
                Directory.CreateDirectory(StateDirectory);
                var history = AiActionHistoryAppendPolicy.Append(
                    CachedActionHistory ?? (AiSystemActionHistoryEntry[])ReadActionHistory(),
                    new AiSystemActionHistoryEntry(DateTime.UtcNow, kind, id, action, reason));
                // Serialize directly as UTF-8 with byte-identical JSON.
                // Publish the new memory snapshot only after atomic durability:
                // a failed write must not appear committed in later UI reads.
                AtomicFileService.WriteAllBytesAtomic(
                    ActionHistoryPath, JsonSerializer.SerializeToUtf8Bytes(history));
                CachedActionHistory = history;
                CachedActionHistoryStamp = ActionHistoryMetadata.Read();
            }
            catch
            {
            }
        }
    }

    // Pre-write intent MUST be durable before touching any Windows resource.
    // A failed intent persistence is a veto, not a best-effort log.
    private void BeginWriteAheadMutation(
        AiSystemRuntimeItemState prior, AiSystemRuntimeItemState intent)
    {
        if (_maintenanceWriteFaulted || _recoverInterruptedTrials)
            throw new InvalidOperationException(
                "AI new Windows intervention blocked until ownership checkpoint recovery.");
        string key = Key(intent.Kind, intent.Id);
        _items[key] = intent;
        if (!PersistItems(writeAhead: true))
        {
            _items[key] = prior;
            _maintenanceWriteFaulted = true; // veto all other mutations this cycle
            throw new IOException("AI mutation denied: durable ownership intent could not be saved.");
        }
        _recoverInterruptedTrials = true;
    }

    private void CommitWriteAheadMutation(
        AiSystemRuntimeItemState intent, AiSystemRuntimeItemState completed)
    {
        string key = Key(intent.Kind, intent.Id);
        _items[key] = completed with { PendingMutation = string.Empty };
        if (!PersistItems())
        {
            _items[key] = intent;
            _recoverInterruptedTrials = true;
            throw new IOException("Windows changed but AI completion record could not be saved; recovery required.");
        }
        _recoverInterruptedTrials =
            AiPendingTrialSelectionPolicy.HasPendingWriteAheadMutation(_items.Values);
    }


}
