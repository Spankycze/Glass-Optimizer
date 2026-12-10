using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryResolveTrustedExecutablePathPhase(
        string file,
        string system32,
        out string resolvedPath,
        out bool requiresExistsCheck)
    {
        resolvedPath = file;
        requiresExistsCheck = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] buffer = new byte[512];
            nint written = spanky_proc_resolve_trusted_path_utf8(
                file, system32, buffer, (nuint)buffer.Length, out byte req);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 65_536)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_proc_resolve_trusted_path_utf8(
                    file, system32, buffer, (nuint)buffer.Length, out req);
            }
            if (written < 0)
                return false;
            requiresExistsCheck = req == 1;
            resolvedPath = requiresExistsCheck
                ? Encoding.UTF8.GetString(buffer, 0, (int)written)
                : file;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}

