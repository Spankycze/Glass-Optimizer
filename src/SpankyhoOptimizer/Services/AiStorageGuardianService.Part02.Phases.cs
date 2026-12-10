using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AiStorageGuardianService
{

    private static async Task<(StorageOptimizationSnapshot Settings, AiStorageDriveStatus[] Drives, List<AiStorageVolumeStatus> Volumes, List<string> Warnings)> ScanStorageInventoryPhaseAsync(CancellationToken token)
    {
        var all = await SystemInsightService.GetStorageAsync(token)
            .WaitAsync(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
        StorageDeviceInsight[] ssds = all.Where(IsInternalSsd).ToArray();
        StorageOptimizationSnapshot settings = await StorageOptimizationService.ReadAsync(token)
            .WaitAsync(TimeSpan.FromSeconds(45), token).ConfigureAwait(false);
        var warnings = new List<string>();
        AiStorageDriveStatus[] drives = ssds.Select(d =>
        {
            if (d.TemperatureC is >= 75)
                warnings.Add($"{d.Name}: teplota {d.TemperatureC:0} °C – může zpomalovat SSD.");
            string h = string.IsNullOrWhiteSpace(d.Health) ? "Unknown" : d.Health;
            if (!string.Equals(h, "Healthy", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(h, "OK", StringComparison.OrdinalIgnoreCase))
                warnings.Add($"{d.Name}: stav disku {h} – automatické opravy pozastaveny; prověřit SMART.");
            if (d.TemperatureC is double t && (!double.IsFinite(t) || t < 0))
                warnings.Add($"{d.Name}: neplatné měření teploty – automatické opravy pozastaveny.");
            return new AiStorageDriveStatus(
                d.Name, d.BusType, h, d.TemperatureC, Math.Round(d.SizeGb, 1));
        }).ToArray();

        var volumes = new List<AiStorageVolumeStatus>();
        foreach (var drive in RustNativeCore.TryGetFixedVolumeSnapshot() ?? Array.Empty<(string Name, ulong AvailableBytes, ulong TotalBytes)>())
        {
            try
            {
                if (drive.AvailableBytes > long.MaxValue || drive.TotalBytes > long.MaxValue)
                    continue;
                var available = DescribeAvailableSpace(
                    drive.Name, checked((long)drive.AvailableBytes), checked((long)drive.TotalBytes));
                volumes.Add(available.Status);
                if (available.LowSpace)
                    warnings.Add($"{drive.Name} zbývá {available.Status.FreeGiB:0.0} GiB " +
                        $"({available.Status.FreePercent:0.0} %): málo místa.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Not every removable/virtual volume is currently accessible.
            }
        }
        return (settings, drives, volumes, warnings);
    }

    private static async Task<(string Action, StorageOptimizationSnapshot Settings)> ScanStorageRepairPhaseAsync(CancellationToken token, StorageOptimizationSnapshot settings, AiStorageDriveStatus[] drives, List<string> warnings)
    {
        string action = "Automatický dohled • nic nebylo potřeba měnit";
        if (settings.TrimEnabled == false)
            warnings.Add("NTFS TRIM je vypnutý.");
        if (settings.ScheduledOptimizeEnabled == false)
            warnings.Add("Plánovaná optimalizace jednotek Windows je vypnutá.");

        var owner = ReadOwnership();
        // The last known durable ownership state. Avoid rewriting identical
        // journal content on a read-only twelve-hour SSD check.
        var persistedOwner = owner;
        // If a user explicitly re-disables a value previously restored by AI,
        // respect it instead of fighting them on each scheduled check.
        if (owner.TrimApplied && settings.TrimEnabled == false && !owner.TrimRecoveryPending)
            owner = owner with { TrimApplied = false, TrimSuppressed = true };
        if (owner.TaskApplied && settings.ScheduledOptimizeEnabled == false && !owner.TaskRecoveryPending)
            owner = owner with { TaskApplied = false, TaskSuppressed = true };
        if (!MayAutomaticallyRepair(owner))
        {
            warnings.Add("SSD: předchozí automatická obnova není ověřená; další zásahy vypnuty, nutná ruční kontrola.");
            action = "SSD: neověřená obnova, automatické změny zablokovány.";
        }

        // Unknown SMART status was previously allowed: there was no warning,
        // so a missing health reading could authorize system-wide repair.
        bool healthyEnough = HasVerifiedHealthyInternalSsds(drives);
        bool canAutoRepair = healthyEnough && MayAutomaticallyRepair(owner) &&
            AiSystemSmoothnessGuardService.AllowsBackgroundExperiment() &&
            !AiPerformanceExperimentCoordinator.IsActive && !token.IsCancellationRequested;
        bool repairTrim = canAutoRepair && settings.TrimEnabled == false &&
                          !owner.TrimApplied && !owner.TrimSuppressed;
        bool repairTask = canAutoRepair && settings.ScheduledOptimizeEnabled == false &&
                          !owner.TaskApplied && !owner.TaskSuppressed;

        if ((repairTrim || repairTask) &&
            AiPerformanceExperimentCoordinator.TryAcquire("storage-maintenance"))
        {
            // Journal the automated intent before any Windows mutations. A crash
            // cannot cause endless automatic reapplication on the next launch.
            var intent = CreateRepairIntent(owner, repairTrim, repairTask);
            try
            {
                SaveOwnership(intent); // crash-safe intent before Windows mutation
                persistedOwner = intent;
                settings = await StorageOptimizationService.RepairSafeSsdDefaultsAsync(
                    repairTrim, repairTask, token).ConfigureAwait(false);
                owner = CompleteVerifiedRepair(intent, repairTrim, repairTask);
                action = $"Windows SSD údržba opravena a ověřena: " +
                         $"{(repairTrim ? "NTFS TRIM " : "")}{(repairTask ? "Scheduled Optimize" : "")}";
                warnings.RemoveAll(x => x is "NTFS TRIM je vypnutý." or
                    "Plánovaná optimalizace jednotek Windows je vypnutá.");
                LogService.Info("storage", "SSD_AI_SAFE_REPAIR_VERIFIED trim=" +
                    repairTrim + " scheduled=" + repairTask);
            }
            catch (Exception ex)
            {
                // Ordinary apply failures have a verified storage-service
                // rollback. AggregateException means rollback ALSO failed:
                // retain the original write-ahead ownership instead of
                // falsely recording restoration and losing recovery evidence.
                bool rollbackUnverified = ex is AggregateException;
                owner = ResolveFailedRepair(owner, intent, repairTrim, repairTask,
                    rollbackUnverified);
                action = rollbackUnverified
                    ? "SSD: automatická oprava i obnova selhala; stav neověřen, nutná ruční kontrola."
                    : "SSD: automatická oprava selhala; další pokusy pozastaveny.";
                if (rollbackUnverified)
                    warnings.Add("SSD: původní stav nelze ověřit; zachován záznam AI a další automatické opravy blokovány.");
                LogService.Error("storage", "SSD AI safe repair failed", ex);
            }
            finally { AiPerformanceExperimentCoordinator.Release("storage-maintenance"); }
        }
        // Retain the crash-safe write-ahead intent and persist any later
        // suppression/rollback changes, but skip redundant journal rewrites.
        if (NeedsOwnershipWrite(persistedOwner, owner))
            SaveOwnership(owner);
        return (action, settings);
    }
}

