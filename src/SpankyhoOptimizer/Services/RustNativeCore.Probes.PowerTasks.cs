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
    public static bool TryDuplicatePowerScheme(Guid source, out Guid created, out int code)
    {
        created = Guid.Empty;
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_duplicate_power_scheme(ref source, out created);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a power scheme, the API behind `powercfg /delete`. Windows refuses
    /// the active scheme, so the caller activates its replacement first.
    public static bool TryDeletePowerScheme(Guid guid, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_power_scheme(ref guid);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Empties the DNS resolver cache, the whole of what `ipconfig /flushdns`
    /// does, without a process and without a localized message to parse.
    public static bool TryFlushDnsCache(out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_flush_dns_cache();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetTcpGlobalState(out int rss, out int autoTuning, out int ecn)
    {
        rss = -1;
        autoTuning = -1;
        ecn = -1;
        if (!IsAvailable || Version < TcpGlobalAbi) return false;
        try
        {
            int result = spanky_get_tcp_global_state(out rss, out autoTuning, out ecn);
            return result == 0 && rss is >= 0 and <= 1 &&
                   autoTuning is >= 0 and <= 4 && ecn is >= 0 and <= 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryGetFirewallState(out int activeProfiles, out int enabledMask)
    {
        activeProfiles = 0;
        enabledMask = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            uint nativeMask;
            int result = spanky_get_firewall_state(out activeProfiles, out nativeMask);
            if (result != 0 || (activeProfiles & ~7) != 0 || nativeMask > 7) return false;
            enabledMask = (int)nativeMask;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetFirewallAllProfiles(bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            code = spanky_set_firewall_all_profiles(enabled ? 1 : 0);
            return code == 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Registers or replaces a task from an XML definition, the call behind
    /// `schtasks /Create /F /TN <name> /XML <file>`. A parent folder that needs
    /// elevation answers with an HRESULT and the caller runs the tool instead.
    public static bool TryRegisterTaskFromXml(string name, string xml, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_register_task_from_xml(name, xml);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a task, the call behind `schtasks /Delete /TN <name> /F`. The code
    /// is returned so a caller can tell an absent task from a refused read.
    public static bool TryDeleteTask(string name, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_task(name);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Reads whether a task is registered and whether it is enabled without a COM
    /// apartment or a scheduler session. False means no verdict, so the caller
    /// keeps its own path; a registered task with `enabled == false` is an answer.
    public static bool TryGetTaskState(string name, out bool registered, out bool enabled)
    {
        registered = false;
        enabled = false;
        if (!IsAvailable || Version < MutationAbi || string.IsNullOrWhiteSpace(name)) return false;
        int flags;
        try
        {
            flags = spanky_get_task_state(name);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        if (flags < 0) return false;
        registered = (flags & 1) != 0;
        enabled = (flags & 2) != 0;
        return true;
    }

    /// Enables or disables one scheduled task through the same scheduler property
    /// `schtasks /Change /Enable` writes. `code` is the HRESULT, with
    /// `SCHED_E_NOT_FOUND` reported as a refusal rather than success.
    public static bool TrySetTaskEnabled(string name, bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < TaskEnableAbi || string.IsNullOrWhiteSpace(name)) return false;
        try
        {
            code = spanky_set_task_enabled(name, enabled ? 1 : 0);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// <summary>
    /// Reads Enabled, the running state and both scheduler run times for a batch of
    /// task paths through one `Schedule.Service` connection, caching each folder the
    /// first time it is addressed. `status` is zero for a task that answered and the
    /// raw HRESULT for one that did not, so the caller keeps its own
    /// absent-versus-refused predicate; `nextDate` and `lastDate` are the OLE `DATE`
    /// values unchanged, which is what the COM binder handed the managed reader.
    /// A null answer means no verdict at all: an older core, an unusable batch or a
    /// scheduler the native reader could not reach.
    /// </summary>
    public static IReadOnlyList<(int Status, bool Enabled, bool Running, double NextDate, double LastDate)>?
        TryGetTaskRuntimeBatch(IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskRuntimeAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = 0;
        nint rows = 0;
        try
        {
            names = Marshal.AllocHGlobal(encoded.Count);
            rows = Marshal.AllocHGlobal(paths.Count * TaskRuntimeRowBytes);
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            if (spanky_get_task_runtime_list(
                    names, encoded.Count / 2, paths.Count, rows,
                    paths.Count * TaskRuntimeRowBytes) != 0)
                return null;
            var result = new List<(int, bool, bool, double, double)>(paths.Count);
            for (int index = 0; index < paths.Count; index++)
            {
                nint row = rows + index * TaskRuntimeRowBytes;
                int flags = Marshal.ReadInt32(row, 4);
                result.Add((
                    Marshal.ReadInt32(row, 0),
                    (flags & 1) != 0,
                    (flags & 2) != 0,
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 8)),
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 16))));
            }
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (rows != 0) Marshal.FreeHGlobal(rows);
            if (names != 0) Marshal.FreeHGlobal(names);
        }
    }

    /// <summary>
    /// Reads one task definition through the typed `IRegisteredTask::Xml` slot, so a
    /// guard or restore comparison no longer needs a `schtasks` process or a COM
    /// binder lookup. The definition travels as UTF-16 and is handed back unchanged.
    /// A true result is an answer: `xml` set, or `hresult` carrying the scheduler's
    /// own refusal, which the caller classifies with its existing
    /// absent-versus-unreadable predicate. False means no verdict, so the caller must
    /// still run its managed COM path instead of reading an empty result as absence.
    /// </summary>
    public static bool TryGetTaskXml(string path, out int hresult, out string? xml)
    {
        hresult = 0;
        xml = null;
        if (!IsAvailable || Version < TaskXmlAbi ||
            string.IsNullOrEmpty(path) || path.Length > 260)
            return false;

        nint status = Marshal.AllocHGlobal(4);
        nint buffer = 0;
        long required = 0;
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                long capacity = attempt == 0 ? _taskXmlHint : required;
                if (capacity <= 0 || capacity > MaxTaskXmlBytes) return false;
                buffer = Marshal.AllocHGlobal((int)capacity);
                Marshal.WriteInt32(status, -1);
                nint written = spanky_get_task_xml_utf16(
                    path, buffer, (nuint)capacity, status);
                int code = Marshal.ReadInt32(status);
                if (code != 0)
                {
                    hresult = code;
                    return true;
                }
                if (written < -1)
                {
                    required = -written;
                    if (required > _taskXmlHint && required <= MaxTaskXmlBytes) _taskXmlHint = (int)required;
                    Marshal.FreeHGlobal(buffer);
                    buffer = 0;
                    continue;
                }
                if (written < 0 || (written & 1) != 0) return false;
                // `written` counts bytes; the definition itself never holds a NUL,
                // so the whole length is the string the scheduler returned.
                xml = Marshal.PtrToStringUni(buffer, (int)(written / 2));
                return true;
            }
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(status);
        }
    }

    /// <summary>
    /// Reads a batch of task definitions over one `Schedule.Service` connection,
    /// caching each folder the first time it is addressed. The guard reads a Logon
    /// and a Boot definition back to back and re-checks both before every
    /// destructive step, so each pair used to pay two full scheduler handshakes.
    /// `hresult` is the scheduler's own refusal for a name it would not read and
    /// `noVerdict` marks a name this reader will not judge, which the caller reads
    /// on its own; a null answer means the whole batch has no verdict.
    /// </summary>
    public static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlBatch(
        IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskXmlBatchAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = Marshal.AllocHGlobal(encoded.Count);
        nint rows = 0;
        long required = 0;
        try
        {
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int capacity = attempt == 0 ? _taskXmlBatchHint : (int)required;
                if (capacity <= 0 || capacity > MaxTaskXmlBatchBytes) return null;
                rows = Marshal.AllocHGlobal(capacity);
                int code = spanky_get_task_xml_batch_utf16(
                    names, encoded.Count / 2, paths.Count, rows, capacity);
                if (code < -1)
                {
                    required = -code;
                    if (required > _taskXmlBatchHint && required <= MaxTaskXmlBatchBytes) _taskXmlBatchHint = (int)required;
                    Marshal.FreeHGlobal(rows);
                    rows = 0;
                    continue;
                }
                if (code != 0) return null;

                var result = new (int, string?, bool)[paths.Count];
                int at = 0;
                for (int index = 0; index < paths.Count; index++)
                {
                    if (at + TaskXmlRowHeaderBytes > capacity) return null;
                    int status = Marshal.ReadInt32(rows, at);
                    int length = Marshal.ReadInt32(rows, at + 4);
                    if (length < 0 || (length & 1) != 0 || length > MaxTaskXmlBytes ||
                        at + TaskXmlRowHeaderBytes + length > capacity)
                        return null;
                    at += TaskXmlRowHeaderBytes;
                    if (status == 0)
                    {
                        result[index] = (0, Marshal.PtrToStringUni(rows + at, length / 2), false);
                    }
                    else
                    {
                        result[index] = (status, null, status == TaskXmlRowNoVerdict);
                    }
                    at += length;
                }
                return result;
            }
            return null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (rows != 0) Marshal.FreeHGlobal(rows);
            Marshal.FreeHGlobal(names);
        }
    }

    /// <summary>
    /// Applies a batch of <c>Enabled</c> changes through one scheduler connection and
    /// answers what the managed enable loop does with each item: applied, already in
    /// the requested state and therefore never written, absent, refused with its
    /// HRESULT, written but not confirmed, cancelled at that item, or a change the
    /// rollback could not re-open. Rows stop where the batch stopped and rollback
    /// rows follow in the order the managed rollback loop reports them, so the caller
    /// rebuilds its error list unchanged. A null answer is no verdict at all — an
    /// older core, an unusable batch or a scheduler the native reader could not
    /// reach — which leaves the managed COM path to raise its own exception.
    /// </summary>
    internal static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledBatchChecked(
        IReadOnlyList<(string Path, bool Enabled)> changes,
        CancellationToken token)
    {
        if (!IsAvailable || Version < TaskEnableBatchAbi || changes is not { Count: > 0 } ||
            changes.Count > 4096)
            return null;

        var encoded = new List<byte>();
        var wanted = new int[changes.Count];
        for (int index = 0; index < changes.Count; index++)
        {
            (string path, bool enabled) = changes[index];
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
            wanted[index] = enabled ? 1 : 0;
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        byte[] names = encoded.ToArray();
        var cancelBox = new int[1];
        GCHandle namesHandle = default;
        GCHandle wantedHandle = default;
        GCHandle cancelHandle = default;
        int capacity = changes.Count * TaskEnableRowBytes * 2;
        nint rows = 0;
        CancellationTokenRegistration registration = default;
        try
        {
            namesHandle = GCHandle.Alloc(names, GCHandleType.Pinned);
            wantedHandle = GCHandle.Alloc(wanted, GCHandleType.Pinned);
            cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            rows = Marshal.AllocHGlobal(capacity);
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            int written = spanky_set_task_enabled_checked(
                namesHandle.AddrOfPinnedObject(), names.Length / 2, changes.Count,
                wantedHandle.AddrOfPinnedObject(), cancelHandle.AddrOfPinnedObject(),
                rows, (nuint)capacity);
            // Zero rows cannot describe a batch, and a negative answer is either an
            // argument the native side will not judge or an unreachable scheduler.
            // Horní mez patří taky: ten samý export vrací 87 jako „odmítnuté
            // argumenty" a buffer pojme dvojnásobek řádků, takže 87 se do něj
            // vejde a nevyřízená paměť by se četla jako verdikty.
            if (written <= 0 || written > changes.Count) return null;
            var verdicts = new List<(int, int, int)>(written);
            for (int row = 0; row < written; row++)
            {
                nint at = rows + row * TaskEnableRowBytes;
                verdicts.Add((
                    Marshal.ReadInt32(at, 0),
                    Marshal.ReadInt32(at, 4),
                    Marshal.ReadInt32(at, 8)));
            }
            return verdicts;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            registration.Dispose();
            if (namesHandle.IsAllocated) namesHandle.Free();
            if (wantedHandle.IsAllocated) wantedHandle.Free();
            if (cancelHandle.IsAllocated) cancelHandle.Free();
            if (rows != 0) Marshal.FreeHGlobal(rows);
        }
    }
}
