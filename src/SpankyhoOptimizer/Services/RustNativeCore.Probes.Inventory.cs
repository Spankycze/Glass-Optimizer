using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal readonly record struct InventoryHealthCounts(
        int ServicesObserved,
        int ServicesStopped,
        int DriversObserved,
        int DriversStopped,
        int PnpDevicesObserved,
        int PnpDevicesPresent,
        int PnpDevicesDisabled,
        int PnpDevicesNotPresent,
        int PnpDevicesOtherProblems);

    internal static InventoryHealthCounts? TryGetInventoryHealthCounts()
    {
        if (!IsAvailable || Version < InventoryHealthCountsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_inventory_health_counts_utf8,
                    ref _inventoryHealthCountsHint, 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            string[] fields = text[..^1].Split('\t');
            if (fields.Length != 9 ||
                !int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int servicesObserved) ||
                !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int servicesStopped) ||
                !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int driversObserved) ||
                !int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int driversStopped) ||
                !int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pnpObserved) ||
                !int.TryParse(fields[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pnpPresent) ||
                !int.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pnpDisabled) ||
                !int.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pnpAbsent) ||
                !int.TryParse(fields[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pnpProblems))
                return null;
            if (servicesObserved < 0 || servicesStopped < 0 || servicesStopped > servicesObserved ||
                driversObserved < 0 || driversStopped < 0 || driversStopped > driversObserved ||
                pnpObserved < 0 || pnpPresent < 0 || pnpDisabled < 0 || pnpAbsent < 0 ||
                pnpProblems < 0 || pnpDisabled > pnpObserved || pnpProblems > pnpPresent ||
                (long)pnpPresent + pnpAbsent != pnpObserved)
                return null;
            return new InventoryHealthCounts(servicesObserved, servicesStopped,
                driversObserved, driversStopped, pnpObserved, pnpPresent,
                pnpDisabled, pnpAbsent, pnpProblems);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_snapshot_utf8,
                    ref _fixedVolumeSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 3 || fields[0].Length != 3 || fields[0][0] is < 'A' or > 'Z' || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        !ulong.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong available) || !ulong.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong total) ||
                        total == 0 || available > total)
                        continue;
                    result.Add((fields[0], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<string>? TryGetFixedDriveRoots()
    {
        var snapshot = TryGetFixedVolumeSnapshot();
        return snapshot?.Select(static x => x.Name).ToArray();
    }

    internal static IReadOnlyList<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeMetadata()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_metadata_utf8,
                    ref _fixedVolumeMetadataHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 5 || fields[0].Length != 3 || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        string.IsNullOrWhiteSpace(fields[1]) || !ulong.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong available) ||
                        !ulong.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong total) || total == 0 || available > total)
                        continue;
                    result.Add((fields[0], fields[1], fields[2], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(uint Index, string Model, string Bus, string Status, ulong SizeBytes, string Firmware, string Pnp, uint Partition, double? Temperature)>? TryGetPhysicalDiskSnapshot()
    {
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_physical_disk_snapshot_utf8(buffer, capacity),
                    ref _physicalDiskSnapshotHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (!text.EndsWith('\n')) return null;
                var result = new List<(uint, string, string, string, ulong, string, string, uint, double?)>();
                foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 9 ||
                        !uint.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint index) ||
                        !ulong.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong sizeBytes) || sizeBytes == 0 ||
                        !uint.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint partition) ||
                        string.IsNullOrWhiteSpace(fields[1]) || string.IsNullOrWhiteSpace(fields[2]) ||
                        string.IsNullOrWhiteSpace(fields[3]) || string.IsNullOrWhiteSpace(fields[6]) ||
                        fields.Any(static field => field.Contains('\t') || field.Contains('\r') || field.Contains('\n')) ||
                        (!string.IsNullOrEmpty(fields[8]) &&
                         (!double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double parsedTemperature) || parsedTemperature <= 0 || parsedTemperature >= 200)))
                        continue;
                    double? temperature = double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : null;
                    result.Add((index, fields[1], fields[2], fields[3], sizeBytes, fields[5], fields[6], partition, temperature));
                }
                return result.Count == 0 ? null : result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (SEHException) { return null; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException or DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyList<(string Kind, string[] Fields)>? TryGetSmbiosMemoryInventory()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => (nint) spanky_try_read_smbios_memory_inventory_utf8(buffer, (uint) capacity),
                    ref _smbiosMemoryInventoryHint, 1024 * 1024, out byte[] bytes))
                return null;
            {
                var rows = new List<(string Kind, string[] Fields)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if ((fields[0] == "B" && fields.Length == 3) || (fields[0] == "R" && fields.Length == 7) ||
                        (fields[0] == "T" && fields.Length == 2))
                        rows.Add((fields[0], fields[1..]));
                }
                return rows.Count == 0 ? null : rows;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Description, long CreationUnixMs)>? TryGetSystemRestoreRecords()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_system_restore_records_utf8(buffer, capacity),
                    ref _systemRestoreRecordsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseRestoreRecords(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Description, long CreationUnixMs)>? ParseRestoreRecords(string text)
    {
        var result = new List<(string, long)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !long.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out long created) ||
                created < -1)
                return null;
            result.Add((fields[0], created));
        }
        return result;
    }

    internal static IReadOnlyList<(string Name, int InstallState)>? TryGetOptionalFeatureStates()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_optional_feature_states_utf8(buffer, capacity),
                    ref _optionalFeatureStatesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseOptionalFeatureStates(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Name, int InstallState)>? ParseOptionalFeatureStates(string text)
    {
        var result = new List<(string, int)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !int.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int state) ||
                state < -1)
                return null;
            result.Add((fields[0], state));
        }
        return result;
    }
}
