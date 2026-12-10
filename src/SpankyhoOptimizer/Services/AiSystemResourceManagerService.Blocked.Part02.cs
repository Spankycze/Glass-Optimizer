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
    private bool PersistItems(bool writeAhead = false, bool unchangedIsSuccess = false)
    {
        // A failed load is NOT an empty journal: never overwrite a damaged
        // ownership record with a fresh snapshot, even during an OFF restore.
        if (!_journalLoadHealthy)
            return false;
        try
        {
            // No mutation of the immutable journal records means the last
            // successfully committed JSON remains current. Keep the original
            // new-mutation vs recovery semantics even on this fast path.
            if (_lastPersistJson.Length != 0 &&
                AiWriteAheadSerializationPolicy.MatchesDurableValues(
                    _lastDurableJournalValues, _items.Values))
                return unchangedIsSuccess;

            var snapshot = _items.Values.OrderBy(x => x.Kind).ThenBy(x => x.Id).ToArray();
            string json = JsonSerializer.Serialize(snapshot);
            // Never persist a checkpoint larger than our own startup/GUI
            // decoder admits: that would strand owned Windows changes after
            // the next restart, even if the disk write itself succeeded.
            if (!AiWriteAheadSerializationPolicy.FitsDurableJournal(
                    json.Length, snapshot.Length))
                return false;
            AiWriteAheadSerializationPolicy.CheckpointDecision checkpoint =
                AiWriteAheadSerializationPolicy.DecideCheckpoint(
                    json, _lastPersistJson, unchangedIsSuccess);
            if (checkpoint != AiWriteAheadSerializationPolicy.CheckpointDecision.WriteRequired)
                return checkpoint == AiWriteAheadSerializationPolicy.CheckpointDecision.AlreadyDurable;
            // An unchanged periodic tick does not need any filesystem
            // metadata probe; create directories only for real writes.
            Directory.CreateDirectory(StateDirectory);
            // Unique sidecar: a fixed name in the writable state directory could
            // be pre-created by another principal or left stale by a crash, and
            // both would then decide where the ownership journal comes from.
            string temp = ItemStatePath + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                if (writeAhead)
                {
                    // Flush the intent to disk before issuing Stop/Disable.
                    // Atomic same-volume rename makes a torn temp irrelevant.
                    // Persist EXACTLY the JSON already compared against the
                    // durable checkpoint; no second serializer pass or risk of
                    // a mismatched UTF-8 payload under mutable journal rows.
                    byte[] bytes = AiWriteAheadSerializationPolicy.EncodeJournalJson(json);
                    using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write,
                               FileShare.None, 4096, FileOptions.WriteThrough))
                    {
                        stream.Write(bytes);
                        stream.Flush(flushToDisk: true);
                    }
                }
                else
                    AtomicFileService.WriteDurableTemp(temp, json);
                // First-install must CREATE, never overwrite a journal another
                // agent wrote after our initial absence check. A collision
                // fails closed instead of destroying its ownership evidence.
                AiJournalSnapshotReadPolicy.CommitSnapshot(
                    temp, ItemStatePath, _journalInitiallyAbsent);
            }
            finally
            {
                // A unique sidecar cannot self-heal by being reused, so a failed
                // swap must not pile it up. The former fixed name is ours to reclaim.
                try { File.Delete(temp); } catch { }
                try { File.Delete(ItemStatePath + ".tmp"); } catch { }
            }
            _journalInitiallyAbsent = false;
            _lastPersistJson = json;
            _lastDurableJournalValues = _items.Values.ToArray();
            // The atomic move is already durable. A failure refreshing
            // IN-MEMORY cache metadata cannot turn it into a failed write:
            // the caller could otherwise revert the intent in RAM while
            // leaving its durable PendingMutation on disk.
            try
            {
                lock (SnapshotGate)
                {
                    CachedItems = snapshot;
                    CachedItemsStamp = ItemsMetadata.Read();
                    CachedItemsRejected = false;
                }
            }
            catch (Exception ex)
            {
                LogService.Error("ai-system",
                    "AI journal saved but optional read cache refresh failed", ex);
            }
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system", "AI System Runtime state persist failed", ex);
            return false;
        }
    }

    private void WriteHealth(
        AiSystemRuntimeConfig config,
        double loadPercent,
        bool gameActive,
        bool realIdle)
    {
        try
        {
            DateTime nowUtc = DateTime.UtcNow;
            double roundedLoad = Math.Round(loadPercent, 1);
            AiMeasuredOptimizationPolicy.HealthEvaluation result =
                AiMeasuredOptimizationPolicy.EvaluateHealth(
                    _items.Values, nowUtc, _lastHealthFingerprint?.LatestTarget);
            AiMeasuredOptimizationPolicy.HealthCounts totals = result.Counts;
            AiMeasuredOptimizationPolicy.Summary measured = result.Measured;
            int managed;
            int sleeping;
            int blocked;
            int managedServices;
            int managedTasks;
            int managedDrivers;
            // This is an actual SCM-verified opt-out, not a measured CPU win.
            // Count the stopped, AI-owned service but never fabricate A/B/A savings.
            if (RustNativeCore.TryAiResourceAggregateHealthCounts(
                new RustNativeCore.AiResourceHealthCountNativeInput
                {
                    Managed = totals.Managed,
                    Sleeping = totals.Sleeping,
                    Blocked = totals.Blocked,
                    ServiceManaged = totals.ServiceManaged,
                    TaskManaged = totals.TaskManaged,
                    DriverManaged = totals.DriverManaged,
                    OptionalTaskManagedCount = _optionalTasks.ManagedCount,
                    SearchManaged = (byte)(_searchOptimization.IsManaged ? 1 : 0),
                    BluetoothManaged = (byte)(_bluetoothOptimization.IsManaged ? 1 : 0),
                    LocationManaged = (byte)(_locationOptimization.IsManaged ? 1 : 0),
                    UnusedPnpManaged = (byte)(_unusedPnpDevices.IsManaged ? 1 : 0),
                    SearchMaintenanceTaskManaged = (byte)(_searchMaintenanceTask.IsManaged ? 1 : 0),
                },
                out RustNativeCore.AiResourceHealthCountNativeOutput aggregated))
            {
                managed = aggregated.Managed;
                sleeping = aggregated.Sleeping;
                blocked = aggregated.Blocked;
                managedServices = aggregated.ServiceManaged;
                managedTasks = aggregated.TaskManaged;
                managedDrivers = aggregated.DriverManaged;
            }
            else
            {
                managed = totals.Managed;
                sleeping = totals.Sleeping;
                blocked = totals.Blocked;
                managedServices = totals.ServiceManaged;
                managedTasks = totals.TaskManaged;
                managedDrivers = totals.DriverManaged;
                if (_searchOptimization.IsManaged)
                {
                    managed++;
                    sleeping++;
                    managedServices++;
                }
                if (_bluetoothOptimization.IsManaged)
                {
                    managed++;
                    sleeping++;
                    managedServices++;
                }
                if (_locationOptimization.IsManaged)
                {
                    managed++;
                    sleeping++;
                    managedServices++;
                }
                if (_unusedPnpDevices.IsManaged)
                {
                    managed++;
                    sleeping++;
                    managedDrivers++;
                }
                int optionalTaskManaged = _optionalTasks.ManagedCount +
                    (_searchMaintenanceTask.IsManaged ? 1 : 0);
                managed += optionalTaskManaged;
                sleeping += optionalTaskManaged;
                managedTasks += optionalTaskManaged;
            }
            var fingerprint = new AiSystemHealthFingerprint(
                config.Enabled, config.ServicesEnabled, config.ScheduledTasksEnabled,
                config.OptionalDevicesEnabled,
                managed, sleeping, blocked, _restoredCount,
                managedServices, managedTasks, managedDrivers,
                measured.ActiveVerified, measured.ConfirmedLast7Days,
                measured.LatestBenefitPp, measured.LatestBenefitPercent,
                measured.LatestTarget, measured.LatestVerifiedUtc,
                measured.LatestObservedAvailableRamBenefitMiB,
                _lastAction, _lastError,
                roundedLoad, gameActive, realIdle);

            bool hasPreviousFingerprint = _lastHealthFingerprint is AiSystemHealthFingerprint;
            bool fingerprintEqual = _lastHealthFingerprint is AiSystemHealthFingerprint previous &&
                previous == fingerprint;
            bool skipHealthWrite = RustNativeCore.TryAiResourceShouldSkipHealthWrite(
                hasPreviousFingerprint,
                fingerprintEqual,
                _lastHealthWriteUtc,
                nowUtc,
                TimeSpan.FromMinutes(2),
                out bool nativeSkipHealthWrite)
                ? nativeSkipHealthWrite
                : fingerprintEqual &&
                  _lastHealthWriteUtc != DateTime.MinValue &&
                  nowUtc - _lastHealthWriteUtc < TimeSpan.FromMinutes(2);
            if (skipHealthWrite)
                return;

            var health = new AiSystemRuntimeHealth(
                nowUtc,
                config.Enabled,
                config.ServicesEnabled,
                config.ScheduledTasksEnabled,
                config.OptionalDevicesEnabled,
                managed,
                sleeping,
                blocked,
                _restoredCount,
                managedServices,
                managedTasks,
                managedDrivers,
                _lastAction,
                _lastError,
                roundedLoad,
                gameActive,
                realIdle,
                measured.ActiveVerified,
                measured.ConfirmedLast7Days,
                measured.LatestBenefitPp,
                measured.LatestBenefitPercent,
                measured.LatestTarget,
                measured.LatestVerifiedUtc,
                measured.LatestObservedAvailableRamBenefitMiB);

            Directory.CreateDirectory(StateDirectory);
            // Serialize directly to UTF-8; retain the existing atomic file
            // replacement and publish health only after durable success.
            // Unique sidecars keep two RuntimeHosts from trampling the same
            // fixed .tmp payload for this shared machine health file.
            AtomicFileService.WriteAllBytesAtomic(
                HealthPath, JsonSerializer.SerializeToUtf8Bytes(health));
            _lastHealthFingerprint = fingerprint;
            _lastHealthWriteUtc = nowUtc;
            lock (SnapshotGate)
            {
                CachedHealth = health;
                CachedHealthStamp = HealthMetadata.Read();
            }
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system", "AI System Runtime health write failed", ex);
        }
    }

    private static string Key(string kind, string id) => kind + "|" + id;

    private static string ShortTask(string path)
    {
        if (RustNativeCore.TryAiResourceShortTaskStartIndex(path, out int startIndex))
            return startIndex > 0 ? path[startIndex..] : path;
        int slash = path.LastIndexOf('\\');
        return slash >= 0 && slash + 1 < path.Length ? path[(slash + 1)..] : path;
    }
}
