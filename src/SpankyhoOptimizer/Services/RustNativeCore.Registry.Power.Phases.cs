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

    internal static IReadOnlyList<DnsUpstreamRow>? TryParseDnsUpstreamPhase(byte[] sourceBytes, nint input)
    {
        try
        {
            Marshal.Copy(sourceBytes, 0, input, sourceBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_parse_dns_upstream_utf8(
                    buffer, capacity, input, (nuint)sourceBytes.Length),
                    ref _dnsUpstreamRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // An empty table is a verdict: the document simply held no call
            // site. Anything that stops short of a whole row is not a table.
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            var rows = new List<DnsUpstreamRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 5) return null;
                if (!int.TryParse(cells[2],
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int port))
                    return null;
                if (cells[0].Length == 0 || cells[1].Length == 0 || cells[4].Length == 0) return null;
                rows.Add(new DnsUpstreamRow(cells[0], cells[1], port, cells[3], cells[4]));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(input); }
    }
}
