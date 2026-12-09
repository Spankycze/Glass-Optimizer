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

    // WMI can still hold its own reference to the sink after the subscription
    // is stopped, so the trampoline is rooted for the whole process lifetime and
    // only the handler is swapped. A collected delegate would leave WMI calling
    // a freed thunk from one of its worker threads.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventIndication(ulong serial);

    private static readonly EventIndication WmiIndication = serial =>
    {
        // Nothing may unwind into the native COM vtable. The handler already
        // logs its own failures; this is only the last net.
        try { Volatile.Read(ref _wmiIndicationHandler)?.Invoke(serial); }
        catch { }
    };

    private static Action<ulong>? _wmiIndicationHandler;

    /// Subscribes to a CIM event query. `0` means WMI accepted the
    /// registration and the callback is live, any other value means nothing is
    /// running and the caller must watch on its own.
    internal static int TryStartWmiEvents(string scope, string query, Action<ulong> onIndication)
    {
        if (!IsAvailable) return -1;
        Volatile.Write(ref _wmiIndicationHandler, onIndication);
        try
        {
            int started = spanky_wmi_events_start(
                scope, query, Marshal.GetFunctionPointerForDelegate(WmiIndication));
            if (started != 0) Volatile.Write(ref _wmiIndicationHandler, null);
            return started;
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (DllNotFoundException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (BadImageFormatException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
    }

    internal static void TryStopWmiEvents()
    {
        Volatile.Write(ref _wmiIndicationHandler, null);
        if (!IsAvailable) return;
        try
        {
            // The export answers with the `STARTED` constant once it has released
            // the sink. Any other value means native disagrees about ownership, so
            // the facade stops being trusted rather than reporting a clean stop.
            if (spanky_wmi_events_stop() != 0) _available = false;
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static int TryGetWmiEventStatus()
    {
        if (!IsAvailable) return int.MinValue;
        try
        {
            return spanky_wmi_events_last_status();
        }
        catch (EntryPointNotFoundException) { return int.MinValue; }
        catch (DllNotFoundException) { _available = false; return int.MinValue; }
        catch (BadImageFormatException) { _available = false; return int.MinValue; }
    }
}
