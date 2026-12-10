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
