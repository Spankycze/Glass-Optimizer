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

    public static bool TryGetActivePowerSchemeNamePhase(out string name)
    {
        name = string.Empty;

        if (!IsAvailable) return false;

        try

        {

            if (!TryReadUtf8Snapshot(spanky_get_active_power_scheme_name_utf8,

                    ref _activeSchemeNameHint, 64 * 1024, out byte[] bytes))

                return false;

            string text = Encoding.UTF8.GetString(bytes).TrimEnd('\0');

            if (text.Length == 0 || text.Contains('\t') || text.Contains('\n')) return false;

            name = text;

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }
    }
}

