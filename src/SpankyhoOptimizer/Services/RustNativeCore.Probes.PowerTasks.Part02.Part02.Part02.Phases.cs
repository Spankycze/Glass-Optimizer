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

    private static (bool Failed, List<byte> Encoded, nint Names) TryGetTaskXmlEncodePhase(IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskXmlBatchAbi || paths is not { Count: > 0 } ||

            paths.Count > 4096)

            return (true, null!, 0);



        var encoded = new List<byte>();

        foreach (string path in paths)

        {

            if (string.IsNullOrEmpty(path) || path.Length > 260) return (true, null!, 0);

            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));

        }

        if (encoded.Count > 4096 * 261 * 2) return (true, null!, 0);



        nint names = Marshal.AllocHGlobal(encoded.Count);
        return (false, encoded, names);
    }

    private static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlRowsPhase(
        IReadOnlyList<string> paths, List<byte> encoded, nint names)
    {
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



                var parse = TryGetTaskXmlParsePhase(rows, capacity, paths.Count);
                if (parse.Handled) return parse.Value;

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

    private static (bool Failed, byte[] Names, int[] Wanted, int[] CancelBox, int Capacity) TrySetTaskEnabledEncodePhase(
        IReadOnlyList<(string Path, bool Enabled)> changes)
    {
        if (!IsAvailable || Version < TaskEnableBatchAbi || changes is not { Count: > 0 } ||

            changes.Count > 4096)

            return (true, null!, null!, null!, 0);



        var encoded = new List<byte>();

        var wanted = new int[changes.Count];

        for (int index = 0; index < changes.Count; index++)

        {

            (string path, bool enabled) = changes[index];

            if (string.IsNullOrEmpty(path) || path.Length > 260) return (true, null!, null!, null!, 0);

            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));

            wanted[index] = enabled ? 1 : 0;

        }

        if (encoded.Count > 4096 * 261 * 2) return (true, null!, null!, null!, 0);



        byte[] names = encoded.ToArray();

        var cancelBox = new int[1];
        int capacity = changes.Count * TaskEnableRowBytes * 2;
        return (false, names, wanted, cancelBox, capacity);
    }

    private static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledInvokePhase(
        IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token, byte[] names, int[] wanted, int[] cancelBox, int capacity)
    {
        return TrySetTaskEnabledInvokePhase2(changes, token, names, wanted, cancelBox, capacity);
    }
}

