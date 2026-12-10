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


}
