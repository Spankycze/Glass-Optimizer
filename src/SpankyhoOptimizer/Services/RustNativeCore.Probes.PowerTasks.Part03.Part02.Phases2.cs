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

    public static bool TryGetFirewallStatePhase(out int activeProfiles, out int enabledMask)
    {
        activeProfiles = 0;

        enabledMask = 0;

        if (!IsAvailable || Version < FirewallAbi) return false;

        try

        {

            uint nativeMask;

            int result = spanky_get_firewall_state(out activeProfiles, out nativeMask);

            if (result != 0 || (activeProfiles & ~7) != 0 || nativeMask > 7) return false;

            enabledMask = (int)nativeMask;

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }
    }
}

