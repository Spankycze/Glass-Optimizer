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


}
