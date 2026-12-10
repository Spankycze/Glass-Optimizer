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

    private static (bool Handled, IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? Value) TryGetTaskXmlParsePhase(nint rows, int capacity, int pathsCount)
    {
                var result = new (int, string?, bool)[pathsCount];

                int at = 0;

                for (int index = 0; index < pathsCount; index++)

                {

                    if (at + TaskXmlRowHeaderBytes > capacity) return (true, null);

                    int status = Marshal.ReadInt32(rows, at);

                    int length = Marshal.ReadInt32(rows, at + 4);

                    if (length < 0 || (length & 1) != 0 || length > MaxTaskXmlBytes ||

                        at + TaskXmlRowHeaderBytes + length > capacity)

                        return (true, null);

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

                return (true, result);
    }
}

