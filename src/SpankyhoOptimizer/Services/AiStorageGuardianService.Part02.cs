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
    // AvailableFreeSpace is what the current user can really consume; using
    // TotalFreeSpace for the percentage while showing AvailableFreeSpace GiB
    // can hide quota-limited volumes and suppress low-disk warnings.
    internal static (AiStorageVolumeStatus Status, bool LowSpace) DescribeAvailableSpace(
        string name, long availableBytes, long totalBytes)
    {
        if (totalBytes <= 0 || availableBytes < 0 || availableBytes > totalBytes)
            throw new ArgumentOutOfRangeException(nameof(availableBytes));
        double percent = availableBytes * 100d / totalBytes;
        double freeGiB = availableBytes / 1073741824d;
        return (new AiStorageVolumeStatus(name, Math.Round(freeGiB, 1),
            Math.Round(percent, 1)), percent < 10 && freeGiB < 25);
    }

    public static async Task<AiStorageGuardianStatus> ScanAsync(CancellationToken token = default)
    {
        var (settings, drives, volumes, warnings) = await ScanStorageInventoryPhaseAsync(token);
        string action;
        (action, settings) = await ScanStorageRepairPhaseAsync(token, settings, drives, warnings);
        var status = new AiStorageGuardianStatus(
            DateTime.UtcNow,
            drives.Count(x => x.Bus.Contains("NVMe", StringComparison.OrdinalIgnoreCase)),
            drives.Count(x => !x.Bus.Contains("NVMe", StringComparison.OrdinalIgnoreCase)),
            settings.TrimEnabled, settings.ScheduledOptimizeEnabled,
            drives, volumes.ToArray(), warnings.ToArray(), action);
        Directory.CreateDirectory(LogService.Root);
        await AtomicFileService.WriteTextAsync(
            StatusPath, JsonSerializer.Serialize(status), token).ConfigureAwait(false);
        StatusCache.InvalidateAfterWrite();
        return status;
    }

    internal static string RunHealthAndAvailableSpaceSmoke()
    {
        var healthy = new AiStorageDriveStatus("Internal", "NVMe", "Healthy", 48, 1000);
        var unknown = healthy with { Health = "Unknown" };
        var failing = healthy with { Health = "Warning" };
        var hot = healthy with { TemperatureC = 75 };
        var invalidTemperature = healthy with { TemperatureC = double.NaN };
        if (!HasVerifiedHealthyInternalSsds([healthy]) ||
            !HasVerifiedHealthyInternalSsds([healthy with { Health = "ok", TemperatureC = null }]) ||
            HasVerifiedHealthyInternalSsds([]) ||
            HasVerifiedHealthyInternalSsds([healthy, unknown]) ||
            HasVerifiedHealthyInternalSsds([failing]) ||
            HasVerifiedHealthyInternalSsds([hot]) ||
            HasVerifiedHealthyInternalSsds([invalidTemperature]))
            throw new InvalidOperationException("SSD unknown/unsafe SMART state authorized an automatic repair.");

        const long gib = 1073741824;
        var quotaLimited = DescribeAvailableSpace("Q:", 5 * gib, 100 * gib);
        var enough = DescribeAvailableSpace("C:", 30 * gib, 100 * gib);
        var lowPercentButEnoughGiB = DescribeAvailableSpace("D:", 50 * gib, 1000 * gib);
        if (!quotaLimited.LowSpace || quotaLimited.Status.FreeGiB != 5 ||
            quotaLimited.Status.FreePercent != 5 ||
            enough.LowSpace || enough.Status.FreePercent != 30 ||
            lowPercentButEnoughGiB.LowSpace || lowPercentButEnoughGiB.Status.FreePercent != 5)
            throw new InvalidOperationException("SSD available-space and quota warning disagreed.");
        bool invalidCapacityRejected = false;
        try { _ = DescribeAvailableSpace("Broken:", 200 * gib, 100 * gib); }
        catch (ArgumentOutOfRangeException) { invalidCapacityRejected = true; }
        if (!invalidCapacityRejected)
            throw new InvalidOperationException("SSD impossible free-space measurement was accepted.");
        return "SSD_AI_HEALTH_SPACE_SMOKE_OK unknownHealthDenied=true " +
            "invalidTemperatureDenied=true availableQuotaPercent=true lowSpace=true writes=0";
    }

    internal static string RunOfflineSmoke()
    {
        string healthSpaceSmoke = RunHealthAndAvailableSpaceSmoke();
        var nvme = new StorageDeviceInsight("NVMe", "SSD", "NVMe", "Healthy",
            "OK", 1000, 0, "", "", "", 48, true);
        var usb = nvme with { Name = "External", BusType = "USB" };
        var hdd = nvme with { Name = "HDD", MediaType = "Fixed hard disk media", BusType = "SATA" };
        var sataSsd = nvme with { Name = "SATA SSD", BusType = "SATA" };
        var usbNvme = nvme with { Name = "USB-to-NVMe", BusType = "USB NVMe" };
        var usbScsi = nvme with { Name = "USB-to-SCSI", BusType = "USB SCSI" };
        var scsiUnknown = nvme with { Name = "Ambiguous SCSI", BusType = "SCSI" };
        var raidUnknown = nvme with { Name = "Ambiguous RAID", BusType = "RAID" };
        var virtualNvme = nvme with { Name = "Virtual", BusType = "Virtual NVMe" };
        // An unsuccessful Trim repair must not drop an earlier AI-owned
        // Scheduled Optimize change; uncertain rollback keeps durable intent.
        var previous = new AutoRepairOwnership(TrimApplied: true);
        var proposed = CreateRepairIntent(previous, trimAttempted: false,
            taskAttempted: true);
        var committed = CompleteVerifiedRepair(proposed, trimAttempted: false,
            taskAttempted: true);
        var verifiedRollback = ResolveFailedRepair(previous, proposed,
            trimAttempted: false, taskAttempted: true, rollbackUnverified: false);
        var unverifiedRollback = ResolveFailedRepair(previous, proposed,
            trimAttempted: false, taskAttempted: true, rollbackUnverified: true);
        const string legacyJson = "{\"TrimApplied\":true,\"TaskApplied\":false," +
            "\"TrimSuppressed\":false,\"TaskSuppressed\":false}";
        if (!IsOwnershipJournalValid(legacyJson) ||
            !ParseOwnership(legacyJson).TrimApplied ||
            !proposed.TaskRecoveryPending || MayAutomaticallyRepair(proposed) ||
            committed.TaskRecoveryPending || !MayAutomaticallyRepair(committed) ||
            committed != previous with { TaskApplied = true } ||
            verifiedRollback != previous with { TaskSuppressed = true } ||
            !verifiedRollback.TrimApplied || verifiedRollback.TaskApplied ||
            !MayAutomaticallyRepair(verifiedRollback) ||
            !unverifiedRollback.TrimApplied || !unverifiedRollback.TaskApplied ||
            !unverifiedRollback.TaskRecoveryPending || !unverifiedRollback.TaskSuppressed ||
            MayAutomaticallyRepair(unverifiedRollback) ||
            !IsOwnershipJournalValid(JsonSerializer.Serialize(unverifiedRollback)) ||
            !ParseOwnership(JsonSerializer.Serialize(unverifiedRollback)).TaskRecoveryPending ||
            IsOwnershipJournalValid(legacyJson[..^1] +
                ",\"TrimRecoveryPending\":null}"))
            throw new InvalidOperationException(
                "SSD AI rollback journal lost ownership or admitted uncertain recovery.");
        const long freq = 10_000;
        const long stamp = 100_000;
        long deadline = stamp + 12 * 60 * 60 * freq;
        if (!IsInternalSsd(nvme) || !IsInternalSsd(sataSsd) ||
            IsInternalSsd(usb) || IsInternalSsd(hdd) ||
            IsInternalSsd(usbNvme) || IsInternalSsd(usbScsi) ||
            IsInternalSsd(scsiUnknown) || IsInternalSsd(raidUnknown) ||
            IsInternalSsd(virtualNvme) ||
            !IsScheduledScanDue(0, stamp, freq) ||
            IsScheduledScanDue(stamp, deadline - 1, freq) ||
            !IsScheduledScanDue(stamp, deadline, freq) ||
            IsScheduledScanDue(stamp, stamp - 1, freq) ||
            IsScheduledScanDue(stamp, deadline, 0) ||
            IsScheduledScanDue(0, 0, freq))
            throw new InvalidOperationException("SSD admission or monotonic 12-hour interval regression.");
        return "SSD_AI_OFFLINE_SMOKE_OK nvme=true sata=true usbBridgeExcluded=true " +
            "scsiRaidUnverified=true twelveHourMonotonic=true windowsWrites=0 " +
            healthSpaceSmoke;
    }
}
