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
    public static bool TryDuplicatePowerScheme(Guid source, out Guid created, out int code)

    {

        created = Guid.Empty;

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_duplicate_power_scheme(ref source, out created);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryDeletePowerScheme(Guid guid, out int code)

    {

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_delete_power_scheme(ref guid);

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryFlushDnsCache(out int code)

    {

        code = 0;

        if (!IsAvailable || Version < MutationAbi) return false;

        try

        {

            code = spanky_flush_dns_cache();

            return true;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    internal static bool TryGetTcpGlobalState(out int rss, out int autoTuning, out int ecn)

    {

        rss = -1;

        autoTuning = -1;

        ecn = -1;

        if (!IsAvailable || Version < TcpGlobalAbi) return false;

        try

        {

            int result = spanky_get_tcp_global_state(out rss, out autoTuning, out ecn);

            return result == 0 && rss is >= 0 and <= 1 &&

                   autoTuning is >= 0 and <= 4 && ecn is >= 0 and <= 1;

        }

        catch (EntryPointNotFoundException) { return false; }

        catch (DllNotFoundException) { _available = false; return false; }

        catch (BadImageFormatException) { _available = false; return false; }

    }

    public static bool TryGetFirewallState(out int activeProfiles, out int enabledMask)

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
