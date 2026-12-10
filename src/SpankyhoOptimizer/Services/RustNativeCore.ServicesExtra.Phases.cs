using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static ServiceRegistryRow? TryReadServiceRegistryPhase(string service, ServiceRegistryFields fields)
    {
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_service_registry_utf8(
                        service, (uint)fields, buffer, capacity),
                    ref _serviceRegistryHint, 64 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return null;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6 || cells[0] != service) return null;
            // The row is emitted in the documented order: name, ImagePath,
            // Type, Start, Enum\Count, Parameters\ServiceDll. Reading the last
            // two cells as one another makes every DWORD look like a path and
            // every path like a DWORD, so the field-presence check below
            // rejected the row and the managed chain re-read the whole key.
            if (!TryReadServiceRegistryCell(cells[1], out string? imagePath) ||
                !TryReadServiceRegistryNumber(cells[2], out int? type) ||
                !TryReadServiceRegistryNumber(cells[3], out int? start) ||
                !TryReadServiceRegistryNumber(cells[4], out int? enumCount) ||
                !TryReadServiceRegistryCell(cells[5], out string? serviceDll))
                return null;
            // A column may only carry data when its bit was requested. The
            // reverse is not required: an absent value is a real answer, and
            // on this machine 728 of 776 service keys lack either the Enum or
            // the Parameters subkey, so demanding that every requested field
            // answered discarded the row and made the caller re-read the key
            // it had just paid for. Callers still guard the fields they need,
            // and a value stored in another form comes back absent, not wrong.
            if (((fields & ServiceRegistryFields.ImagePath) == 0 && imagePath != null) ||
                ((fields & ServiceRegistryFields.Type) == 0 && type != null) ||
                ((fields & ServiceRegistryFields.Start) == 0 && start != null) ||
                ((fields & ServiceRegistryFields.EnumCount) == 0 && enumCount != null) ||
                ((fields & ServiceRegistryFields.ServiceDll) == 0 && serviceDll != null))
                return null;
            return new ServiceRegistryRow(service, imagePath, type, start, enumCount, serviceDll);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }
}
