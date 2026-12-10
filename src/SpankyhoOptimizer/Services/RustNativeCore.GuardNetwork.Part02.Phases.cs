using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryBuildGuardCreateArgumentsPhase(
        string normalizedGuid,
        string hostPath,
        bool boot,
        int epp,
        int coreMin,
        int incThreshold,
        int decThreshold,
        int perfCheckMs,
        out string arguments)
    {
        arguments = string.Empty;
        if (!GuardNetworkAvailable || string.IsNullOrEmpty(normalizedGuid) || string.IsNullOrEmpty(hostPath))
            return false;
        try
        {
            var nativeParams = new PowerPlanGuardCreateParamsNative
            {
                Epp = epp,
                CoreMin = coreMin,
                IncThreshold = incThreshold,
                DecThreshold = decThreshold,
                PerfCheckMs = perfCheckMs,
                Boot = (byte)(boot ? 1 : 0),
            };
            nint probe = spanky_ppg_build_create_arguments(
                normalizedGuid, hostPath, in nativeParams, null, 0);
            if (probe >= -1)
                return false;
            nint required = -probe;
            if (required <= 1 || required > 65_536)
                return false;
            byte[] buffer = new byte[(int)required];
            nint written = spanky_ppg_build_create_arguments(
                normalizedGuid, hostPath, in nativeParams, buffer, (nuint)buffer.Length);
            if (written < 0 || written >= buffer.Length)
                return false;
            arguments = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { _guardNetworkAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}

