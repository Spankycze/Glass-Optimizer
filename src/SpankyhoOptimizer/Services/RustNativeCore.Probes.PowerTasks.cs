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


    public static bool TryGetActivePowerScheme(out Guid guid)

    {

        guid = default;

        if (!IsAvailable) return false;

        try { return spanky_get_active_power_scheme(out guid) == 0; }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }


    private static int _activeSchemeNameHint = 4 * 1024;


    public static bool TryGetActivePowerSchemeName(out string name)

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


    public static bool TrySetActivePowerScheme(Guid guid)

    {

        if (!IsAvailable) return false;

        try { return spanky_set_active_power_scheme(ref guid) == 0; }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }


    public static bool TryReadAcPowerValueIndex(

        Guid scheme, Guid subgroup, Guid setting, out uint value)

    {

        value = 0;

        if (!IsAvailable) return false;

        try { return spanky_read_ac_power_value_index(ref scheme, ref subgroup, ref setting, out value) == 0; }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }


    /// Writes the AC value index of one setting of one scheme, the API behind

    /// `powercfg /setacvalueindex`. `code` is the HRESULT; the caller still reads

    /// the value back, exactly as it did after the tool ran.

    public static bool TryWriteAcPowerValueIndex(

        Guid scheme, Guid subgroup, Guid setting, uint value, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_write_ac_power_value_index(ref scheme, ref subgroup, ref setting, value);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }


    /// Writes against the active scheme, which is the only thing the alias

    /// `SCHEME_CURRENT` selects.

    public static bool TryWriteActiveSchemeAcValueIndex(

        Guid subgroup, Guid setting, uint value, out int code)

    {

        code = 0;

        if (!TryGetActivePowerScheme(out Guid scheme)) return false;

        return TryWriteAcPowerValueIndex(scheme, subgroup, setting, value, out code);

    }


    /// Creates a copy of a power scheme and reports its new GUID, the API behind

    /// `powercfg /duplicatescheme`.


    /// Removes a power scheme, the API behind `powercfg /delete`. Windows refuses

    /// the active scheme, so the caller activates its replacement first.


    /// Empties the DNS resolver cache, the whole of what `ipconfig /flushdns`

    /// does, without a process and without a localized message to parse.


    /// Registers or replaces a task from an XML definition, the call behind

    /// `schtasks /Create /F /TN <name> /XML <file>`. A parent folder that needs

    /// elevation answers with an HRESULT and the caller runs the tool instead.


    /// Removes a task, the call behind `schtasks /Delete /TN <name> /F`. The code

    /// is returned so a caller can tell an absent task from a refused read.


    /// Reads whether a task is registered and whether it is enabled without a COM

    /// apartment or a scheduler session. False means no verdict, so the caller

    /// keeps its own path; a registered task with `enabled == false` is an answer.


    /// Enables or disables one scheduled task through the same scheduler property

    /// `schtasks /Change /Enable` writes. `code` is the HRESULT, with

    /// `SCHED_E_NOT_FOUND` reported as a refusal rather than success.


}

