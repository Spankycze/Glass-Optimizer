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

    internal static IReadOnlyList<ServiceControllerStatus>? TryGetServiceDependentsStatusPhase(string serviceName)
    {
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_service_dependents_status_utf8(serviceName,buffer, capacity),
                    ref _serviceDependentsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0) return Array.Empty<ServiceControllerStatus>();
                if (!text.EndsWith('\n')) return null;

                var result = new List<ServiceControllerStatus>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] lines = text.Split('\n');
                for (int index = 0; index < lines.Length; index++)
                {
                    string line = lines[index];
                    if (line.Length == 0 && index == lines.Length - 1) continue; // final newline
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || separator == line.Length - 1 ||
                        string.IsNullOrWhiteSpace(line[..separator]) ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 ||
                        !seen.Add(line[..separator]) ||
                        !uint.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint state) || state is < 1 or > 7)
                        return null;
                    result.Add((ServiceControllerStatus)state);
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }
}
