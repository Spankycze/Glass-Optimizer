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
    private const uint ToolOutputVerdictAbi = 0x000D3600;

    private static int _googleDriveIdsHint = 4 * 1024;
    private static int _cpuArchitectureHint = 64;

    // `bcdedit /enum {current}` was the last primary read that started a process,
    // and what its callers ask of it is whether one named setting is there. The
    // rows are the store's own element values under a table limited to the ids
    // whose spelling the tool was seen to produce, so a row here is a line the
    // tool would have printed: separated by a tab, which every whitespace class
    // below already treats as a separator, and complete or absent. A `{current}`
    // that cannot be resolved uniquely, an enumeration that stops short or a
    // payload that contradicts its element id yields null and the caller runs the
    // tool, which is also what happens on a core without this export.
    private const uint BcdStoreAbi = 0x000D4300;

    private static int _bcdCurrentRowsHint = 4 * 1024;

    internal static string? TryGetBcdCurrentRows()
    {
        if (!IsAvailable || Version < BcdStoreAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_bcd_current_rows_utf8(buffer, capacity),
                    ref _bcdCurrentRowsHint, 64 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // The core only ever answers with whole rows, so a payload that does
            // not end its last row is not an answer this reader can trust.
            if (bytes.Length != 0 && !text.EndsWith('\n')) return null;
            return text;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadBcdHypervisorOff(string? text, out bool off)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_hypervisor_off, out off);

    internal static bool TryReadBcdTimerOverride(string? text, out bool overridden)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_timer_override, out overridden);

    internal static bool TryReadIpv6TransitionDisabled(string? text, out bool disabled)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_ipv6_transition_disabled, out disabled);

    private static bool ReadToolVerdict(
        uint requiredVersion, string? text, Func<string, int> ask, out bool answer)
    {
        answer = false;
        if (!IsAvailable || Version < requiredVersion || text is null || text.Contains('\0'))
            return false;
        try
        {
            int verdict = ask(text);
            if (verdict < 0) return false;
            answer = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A privileged launch contract decides whether an elevated process may be
    // started at all, so a core that is certain about a rejection answers with
}
