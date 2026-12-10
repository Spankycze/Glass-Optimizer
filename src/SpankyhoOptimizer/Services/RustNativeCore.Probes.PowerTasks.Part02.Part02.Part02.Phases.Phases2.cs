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

    private static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledInvokePhase2(
        IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token, byte[] names, int[] wanted, int[] cancelBox, int capacity)
    {
        GCHandle namesHandle = default;
        GCHandle wantedHandle = default;
        GCHandle cancelHandle = default;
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

