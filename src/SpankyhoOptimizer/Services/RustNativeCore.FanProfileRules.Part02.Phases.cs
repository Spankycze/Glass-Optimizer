using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryFanWatchdogParseHeartbeatBytesPhase(
        ReadOnlySpan<byte> bytes,
        out bool valid,
        out int pid,
        out DateTime reportedUtc)
    {
        valid = false;
        pid = 0;
        reportedUtc = default;
        if (!FanProfileRulesAvailable)
            return false;
        if (bytes.IsEmpty)
        {
            valid = false;
            return true;
        }
        try
        {
            int rc = spanky_fan_watchdog_parse_heartbeat_bytes(
                ref MemoryMarshal.GetReference(bytes),
                (nuint)bytes.Length,
                out int parsedPid,
                out long ticks);
            if (rc < 0)
                return false;
            if (rc == 1)
            {
                valid = true;
                pid = parsedPid;
                reportedUtc = new DateTime(ticks, DateTimeKind.Utc);
            }
            return true;
        }
        catch (EntryPointNotFoundException) { _fanProfileRulesAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}

