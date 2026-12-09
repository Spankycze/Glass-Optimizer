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
    internal static bool? TryAreAllTrayIconsPromoted(CancellationToken token)
    {
        if (!IsAvailable || Version < TrayIconsAbi) return null;
        token.ThrowIfCancellationRequested();

        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        nint cancel = nint.Zero;
        try
        {
            if (token.CanBeCanceled)
            {
                int[] cancelBox = { 0 };
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
                cancel = handle.AddrOfPinnedObject();
            }
            int verdict = spanky_tray_icons_all_promoted(cancel);
            token.ThrowIfCancellationRequested();
            return verdict switch
            {
                1 => true,
                0 => false,
                _ => null,
            };
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    // The CIM exports are pure queries, so asking for the size first would run
    // the whole WMI enumeration twice. A buffer that already fits is the normal
    // case; only an oversized answer pays for the second round.
}
