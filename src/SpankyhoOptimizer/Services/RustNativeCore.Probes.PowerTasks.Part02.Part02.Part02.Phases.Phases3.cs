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

    private static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlRowsPhasePhase(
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
}

