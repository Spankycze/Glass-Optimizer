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

    public static IReadOnlyList<(int Status, bool Enabled, bool Running, double NextDate, double LastDate)>? TryGetTaskRuntimeBatchInvokePhase(List<byte> encoded, IReadOnlyList<string> paths)
    {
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
}

