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

    internal static IReadOnlyList<(uint Index, string Model, string Bus, string Status, ulong SizeBytes, string Firmware, string Pnp, uint Partition, double? Temperature)>? TryGetPhysicalDiskSnapshotPhase()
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
}

