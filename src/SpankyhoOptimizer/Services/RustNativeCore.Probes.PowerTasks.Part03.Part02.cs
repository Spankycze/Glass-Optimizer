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
    public static bool TryGetFirewallState(out int activeProfiles, out int enabledMask)

    {

        return TryGetFirewallStatePhase(out activeProfiles, out enabledMask);
    }

    public static bool TrySetFirewallAllProfiles(bool enabled, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < FirewallAbi) return false;

        try

        {

            code = spanky_set_firewall_all_profiles(enabled ? 1 : 0);

            return code == 0;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryRegisterTaskFromXml(string name, string xml, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_register_task_from_xml(name, xml);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryDeleteTask(string name, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_delete_task(name);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryGetTaskState(string name, out bool registered, out bool enabled)

    {

        return TryGetTaskStatePhase(name, out registered, out enabled);
    }

    public static bool TrySetTaskEnabled(string name, bool enabled, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < TaskEnableAbi || string.IsNullOrWhiteSpace(name)) return false;

        try

        {

            code = spanky_set_task_enabled(name, enabled ? 1 : 0);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }
}
