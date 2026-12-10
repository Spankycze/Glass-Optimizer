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

    private static bool TryReadUtf8SnapshotPhase(
        Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        nint capacity = hintBytes;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (capacity <= 0 || capacity > maxBytes) return false;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                // A negative answer is always the exact size required, never a
                // partial copy, so a too-small guess can be retried once.
                nint written = read(buffer, (nuint)capacity);
                // `-1` is the exports' own "no verdict" code; `0` is a valid
                // empty payload and must not be mistaken for a failed read.
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxBytes) return false;
                    // Only ever grow the guess: shrinking it would make a second
                    // consumer of the same export pay for another rerun.
                    if (needed > hintBytes) hintBytes = (int)needed;
                    capacity = (nint)needed;
                    continue;
                }
                if (written < 0) return false;
                payload = new byte[(int)written];
                if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return false;
    }
}

