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

    internal static bool TryReadServiceCatalogPhase(out ServiceInfo[] services)
    {
        services = Array.Empty<ServiceInfo>();
        if (!IsAvailable || Version < ServiceCatalogAbi) return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_service_catalog_utf8(buffer, capacity),
                    ref _serviceCatalogHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            if (bytes.Length == 0) return true;
            if (bytes[^1] != (byte)'\n') return false;
            var list = new List<ServiceInfo>(512);
            int lineStart = 0;
            while (lineStart < bytes.Length)
            {
                int newline = bytes.AsSpan(lineStart).IndexOf((byte)'\n');
                if (newline < 0) return false;
                ReadOnlySpan<byte> line = bytes.AsSpan(lineStart, newline);
                int first = line.IndexOf((byte)'\t');
                if (first <= 0) return false;
                int second = line[(first + 1)..].IndexOf((byte)'\t');
                if (second < 0) return false;
                second += first + 1;
                if (second == first + 1) return false;
                int third = line[(second + 1)..].IndexOf((byte)'\t');
                if (third < 0) return false;
                third += second + 1;
                if (third == second + 1 || line[(third + 1)..].IndexOf((byte)'\t') >= 0)
                    return false;
                if (!TryDecodeCatalogCell(line[..first], out string? name) ||
                    !TryDecodeCatalogCell(line[(second + 1)..third], out string? displayName) ||
                    !TryDecodeCatalogCell(line[(third + 1)..], out string? imagePath) ||
                    name == null || name.Length == 0 || displayName == null || imagePath == null ||
                    !Utf8Parser.TryParse(line[(first + 1)..second], out int startType, out int consumed) ||
                    consumed != second - first - 1)
                    return false;
                list.Add(new ServiceInfo(name, displayName, startType, imagePath));
                lineStart += newline + 1;
            }
            services = list.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }
}

