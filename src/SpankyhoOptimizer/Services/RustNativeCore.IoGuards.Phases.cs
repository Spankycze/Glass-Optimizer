using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryReadCrashLoopRegistryStatePhase(
        string subkey,
        out bool present,
        out StartupState? state)
    {
        present = false;
        state = null;
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(subkey))
            return false;
        try
        {
            var versionBuf = new ushort[256];
            int rc = spanky_crash_loop_read_hkcu(
                subkey,
                versionBuf,
                (uint)versionBuf.Length,
                out uint versionLen,
                out int failures,
                out long startBinary,
                out long completeBinary);
            if (rc == 0)
            {
                present = false;
                state = null;
                return true;
            }
            if (rc != 1 || versionLen == 0 || versionLen > (uint)versionBuf.Length || startBinary == 0)
                return false;

            string version = new string(MemoryMarshal.Cast<ushort, char>(versionBuf.AsSpan(0, (int)versionLen)));
            if (string.IsNullOrWhiteSpace(version))
            {
                present = false;
                state = null;
                return true;
            }

            DateTime start = DateTime.FromBinary(startBinary);
            DateTime? complete = completeBinary == 0 ? null : DateTime.FromBinary(completeBinary);
            present = true;
            state = new StartupState(version, failures, start, complete);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}

