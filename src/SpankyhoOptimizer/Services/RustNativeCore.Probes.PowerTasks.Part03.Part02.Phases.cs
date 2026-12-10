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

    public static bool TryGetTaskStatePhase(string name, out bool registered, out bool enabled)
    {
        registered = false;

        enabled = false;

        if (!IsAvailable || Version < MutationAbi || string.IsNullOrWhiteSpace(name)) return false;

        int flags;

        try

        {

            flags = spanky_get_task_state(name);

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

        if (flags < 0) return false;

        registered = (flags & 1) != 0;

        enabled = (flags & 2) != 0;

        return true;
    }
}

