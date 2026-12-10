using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record AiStorageDriveStatus(
    string Name, string Bus, string Health, double? TemperatureC, double CapacityGiB);

public sealed record AiStorageVolumeStatus(
    string Drive, double FreeGiB, double FreePercent);

public sealed record AiStorageGuardianStatus(
    DateTime UpdatedUtc, int NvmeCount, int SataSsdCount,
    bool? NtfsTrimEnabled, bool? ScheduledOptimizationEnabled,
    AiStorageDriveStatus[] Drives, AiStorageVolumeStatus[] Volumes,
    string[] Warnings, string LastAction);

// All checks run only via the EXISTING FanAgent's quiet AI cycle.
// No permanent process, drive writes, defrag, synthetic benchmark or disk polling loop.
public static partial class AiStorageGuardianService
{
    // Recovery flags are optional for older four-field journals. When the
    // storage rollback itself fails, preserve the write-ahead ownership and
    // require explicit human verification before any later automatic repair.
    internal sealed record AutoRepairOwnership(
        bool TrimApplied = false, bool TaskApplied = false,
        bool TrimSuppressed = false, bool TaskSuppressed = false,
        bool TrimRecoveryPending = false, bool TaskRecoveryPending = false);
    private static readonly object ScheduleGate = new();
    private static bool _inFlight;
    // Twelve-hour cooldown uses elapsed monotonic time: Windows clock/NTP
    // changes must not repeatedly start or indefinitely defer SSD scans.
    private static long _lastScheduledStamp;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(12);
    private static readonly string StatusPath = Path.Combine(LogService.Root, "ai-storage-guardian.json");
    // Storage checks run at most every 12 hours. Reuse the parsed status on
    // repeated GUI visits unless the atomic on-disk snapshot really changed.
    private static readonly ObservedJsonSnapshotCache<AiStorageGuardianStatus> StatusCache = new(StatusPath);
    private static readonly string OwnershipPath = Path.Combine(LogService.Root, "ai-storage-ownership.json");

    public static void ScheduleIfDue(CancellationToken token)
    {
        if (token.IsCancellationRequested ||
            !AiSystemSmoothnessGuardService.AllowsBackgroundExperiment() ||
            AiPerformanceExperimentCoordinator.IsActive)
            return;

        lock (ScheduleGate)
        {
            long stamp = Stopwatch.GetTimestamp();
            if (_inFlight || !IsScheduledScanDue(_lastScheduledStamp, stamp,
                    Stopwatch.Frequency)) return;
            _inFlight = true;
            // Also protects against repeatedly failing WMI/storage providers.
            _lastScheduledStamp = stamp;
        }
        SafeTaskService.Forget(ScanScheduledAsync(token), "storage", "SSD/NVMe autonomous guard");
    }

    private static async Task ScanScheduledAsync(CancellationToken token)
    {
        try { await ScanAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { LogService.Error("storage", "SSD AI background check failed", ex); }
        finally { lock (ScheduleGate) _inFlight = false; }
    }

    public static AiStorageGuardianStatus? ReadLatest()
    {
        try
        {
            return StatusCache.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LogService.Error("storage", "SSD AI status read failed", ex);
            return null;
        }
    }

    private static AutoRepairOwnership ReadOwnership()
    {
        try
        {
            // File.Exists silently returns false on access errors. Read directly to fail closed.
            return ParseOwnership(File.ReadAllText(OwnershipPath));
        }
        catch (FileNotFoundException) { return new AutoRepairOwnership(); }
        catch (DirectoryNotFoundException) { return new AutoRepairOwnership(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            LogService.Error("storage", "SSD AI ownership read failed; automatic repair blocked", ex);
            throw new InvalidDataException("SSD ownership journal nelze ověřit; automatické zásahy jsou zablokovány.", ex);
        }
    }

    internal static bool IsOwnershipJournalValid(string json)
    {
        try { _ = ParseOwnership(json); return true; }
        catch (JsonException) { return false; }
        catch (InvalidDataException) { return false; }
    }

    private static AutoRepairOwnership ParseOwnership(string json)
    {
        using var document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !HasBoolean("TrimApplied") || !HasBoolean("TaskApplied") ||
            !HasBoolean("TrimSuppressed") || !HasBoolean("TaskSuppressed") ||
            !OptionalBoolean("TrimRecoveryPending") ||
            !OptionalBoolean("TaskRecoveryPending"))
            throw new InvalidDataException("SSD ownership journal je neúplný; automatická oprava je zakázána.");
        return JsonSerializer.Deserialize<AutoRepairOwnership>(json)
            ?? throw new InvalidDataException("SSD ownership journal neobsahuje platná data.");

        bool HasBoolean(string key) => root.TryGetProperty(key, out var value) &&
            value.ValueKind is JsonValueKind.True or JsonValueKind.False;
        bool OptionalBoolean(string key) =>
            !root.TryGetProperty(key, out var value) ||
            value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    }

    internal static bool NeedsOwnershipWrite(AutoRepairOwnership persisted, AutoRepairOwnership current) =>
        persisted != current;

    // A successful rollback must not erase PREVIOUS AI-owned changes in the
    // dimension not attempted. A failed rollback is not proof of restoration:
    // keep the crash-safe intent and block all future automatic SSD writes.
    internal static AutoRepairOwnership CreateRepairIntent(
        AutoRepairOwnership previous, bool trimAttempted, bool taskAttempted) =>
        previous with
        {
            TrimApplied = previous.TrimApplied || trimAttempted,
            TaskApplied = previous.TaskApplied || taskAttempted,
            TrimRecoveryPending = previous.TrimRecoveryPending || trimAttempted,
            TaskRecoveryPending = previous.TaskRecoveryPending || taskAttempted
        };

    internal static AutoRepairOwnership CompleteVerifiedRepair(
        AutoRepairOwnership intent, bool trimAttempted, bool taskAttempted) =>
        intent with
        {
            TrimRecoveryPending = intent.TrimRecoveryPending && !trimAttempted,
            TaskRecoveryPending = intent.TaskRecoveryPending && !taskAttempted
        };

    internal static AutoRepairOwnership ResolveFailedRepair(
        AutoRepairOwnership before, AutoRepairOwnership intent,
        bool trimAttempted, bool taskAttempted, bool rollbackUnverified) =>
        rollbackUnverified
            ? intent with
            {
                TrimSuppressed = before.TrimSuppressed || trimAttempted,
                TaskSuppressed = before.TaskSuppressed || taskAttempted,
                TrimRecoveryPending = before.TrimRecoveryPending || trimAttempted,
                TaskRecoveryPending = before.TaskRecoveryPending || taskAttempted
            }
            : before with
            {
                TrimSuppressed = before.TrimSuppressed || trimAttempted,
                TaskSuppressed = before.TaskSuppressed || taskAttempted
            };

    internal static bool MayAutomaticallyRepair(AutoRepairOwnership ownership) =>
        !ownership.TrimRecoveryPending && !ownership.TaskRecoveryPending;

    private static void SaveOwnership(AutoRepairOwnership owner)
    {
        Directory.CreateDirectory(LogService.Root);
        AtomicFileService.WriteText(OwnershipPath, JsonSerializer.Serialize(owner));
    }

    internal static bool IsScheduledScanDue(long lastStamp, long nowStamp, long frequency) =>
        nowStamp > 0 && frequency > 0 &&
        (lastStamp == 0 ||
         (nowStamp >= lastStamp &&
          (nowStamp - (double)lastStamp) / frequency >= CheckInterval.TotalSeconds));

    private static bool IsInternalSsd(StorageDeviceInsight disk)
    {
        string bus = (disk.BusType ?? string.Empty).Trim();
        string media = disk.MediaType ?? string.Empty;
        // A USB-to-NVMe/SCSI bridge still denotes an EXTERNAL disk. Never
        // enable computer-wide SSD auto-repair on that evidence alone.
        if (bus.Length == 0 ||
            new[] { "USB", "UASP", "External", "Removable", "iSCSI", "Virtual",
                    "FileBacked", "1394", "FireWire", "SD", "MMC" }
                .Any(kind => bus.Contains(kind, StringComparison.OrdinalIgnoreCase)))
            return false;
        // SCSI and RAID alone do not prove an internal physical device.
        bool internalBus = new[] { "NVMe", "SATA", "ATA", "SAS", "PCIe" }
            .Any(kind => bus.Equals(kind, StringComparison.OrdinalIgnoreCase));
        bool solid = bus.Equals("NVMe", StringComparison.OrdinalIgnoreCase) ||
            media.Contains("SSD", StringComparison.OrdinalIgnoreCase) ||
            media.Contains("Solid", StringComparison.OrdinalIgnoreCase);
        return internalBus && solid;
    }

    // Only a positively healthy internal SSD is evidence sufficient for an
    // unattended system-wide TRIM/scheduled-optimization repair. Unknown SMART
    // status is observation-only; a missing temperature is tolerated because
    // many drivers do not expose it, but invalid/hot readings fail closed.
    internal static bool IsSafeForAutomaticStorageRepair(AiStorageDriveStatus drive) =>
        (string.Equals(drive.Health, "Healthy", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(drive.Health, "OK", StringComparison.OrdinalIgnoreCase)) &&
        (drive.TemperatureC is null ||
         (double.IsFinite(drive.TemperatureC.Value) &&
          drive.TemperatureC.Value is >= 0 and < 75));

    internal static bool HasVerifiedHealthyInternalSsds(
        IReadOnlyList<AiStorageDriveStatus> drives) =>
        drives.Count > 0 && drives.All(IsSafeForAutomaticStorageRepair);


}
