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

    internal static InventoryHealthCounts? TryGetInventoryHealthCountsPhase()
    {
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
}
