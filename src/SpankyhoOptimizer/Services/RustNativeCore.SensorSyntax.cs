using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint SensorSyntaxRulesAbi = 0x000D9000;

    internal const int SensorHwFlagGpu = 1 << 0;
    internal const int SensorHwFlagBoard = 1 << 1;

    internal const int SensorTempActionNone = 0;
    internal const int SensorTempActionLogMissing = 1;
    internal const int SensorTempActionLogRecovered = 2;

    internal const int PsSyntaxOk = 0;
    internal const int PsPwshParseOk = 0;
    internal const int PsPwshParseProcessFailed = 1;
    internal const int PsPwshParseSyntaxInvalid = 2;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_sensor_classify_hardware(
        byte isGpuType,
        byte isMotherboardType,
        [MarshalAs(UnmanagedType.LPWStr)] string? hardwareTypeName,
        [MarshalAs(UnmanagedType.LPWStr)] string? hardwareName);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_sensor_eval_missing_temp_transition(
        byte hasCpuTemp,
        byte wasMissing,
        long nowUtcTicks,
        long lastLogUtcTicks,
        out byte outNextMissing,
        out long outNextLastLogTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nvapi_may_probe(
        byte probed,
        long nowTicks,
        long lastProbeTicks,
        long frequency);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nvapi_parse_pstates_utilization(
        int nvapiStatus,
        nint buffer,
        nuint bufferLen,
        out int outPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nvapi_parse_thermal_temperature(
        int nvapiStatus,
        nint buffer,
        nuint bufferLen,
        out int outCelsius);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nvapi_record_failure(
        int currentFailures,
        out int outNextFailures);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_nvapi_validate_abi_policy(
        int bufferBytes,
        int pstatesBytes,
        int pstatesVersion,
        int thermalBytes,
        int thermalVersion);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_ps_validate_syntax_utf8(
        [In] byte[] scriptUtf8,
        nuint scriptLen,
        [Out] byte[]? outErrorBuf,
        nuint outErrorCap,
        out int outStatus,
        out uint outLine,
        out uint outTokenCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_ps_classify_pwsh_parse_output_utf8(
        byte success,
        [In] byte[]? stdoutUtf8,
        nuint stdoutLen,
        [In] byte[]? stderrUtf8,
        nuint stderrLen,
        [Out] byte[]? outMsgBuf,
        nuint outMsgCap,
        out int outStatus);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_ps_extract_path_candidates_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string? pathEnv,
        [MarshalAs(UnmanagedType.LPWStr)] string? fileName,
        [Out] byte[]? outBuf,
        nuint outCap);

    internal static bool TryClassifySensorHardware(
        bool isGpuType,
        bool isMotherboardType,
        string? hardwareTypeName,
        string? hardwareName,
        out bool isGpu,
        out bool isBoard)
    {
        isGpu = false;
        isBoard = false;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int flags = spanky_sensor_classify_hardware(
                (byte)(isGpuType ? 1 : 0),
                (byte)(isMotherboardType ? 1 : 0),
                hardwareTypeName,
                hardwareName);
            if (flags < 0)
                return false;
            isGpu = (flags & SensorHwFlagGpu) != 0;
            isBoard = (flags & SensorHwFlagBoard) != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryEvalMissingCpuTempTransition(
        bool hasCpuTemp,
        bool wasMissing,
        DateTime nowUtc,
        DateTime lastLogUtc,
        out int action,
        out bool nextMissing,
        out DateTime nextLastLogUtc)
    {
        action = SensorTempActionNone;
        nextMissing = wasMissing;
        nextLastLogUtc = lastLogUtc;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_sensor_eval_missing_temp_transition(
                (byte)(hasCpuTemp ? 1 : 0),
                (byte)(wasMissing ? 1 : 0),
                nowUtc.Ticks,
                lastLogUtc.Ticks,
                out byte rawNextMissing,
                out long rawNextTicks);
            if (result is < SensorTempActionNone or > SensorTempActionLogRecovered)
                return false;
            action = result;
            nextMissing = rawNextMissing != 0;
            nextLastLogUtc = rawNextTicks <= 0
                ? DateTime.MinValue
                : new DateTime(rawNextTicks, DateTimeKind.Utc);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryNvapiMayProbe(
        bool probed,
        long nowTicks,
        long lastProbeTicks,
        long frequency,
        out bool mayProbe)
    {
        mayProbe = false;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_nvapi_may_probe(
                (byte)(probed ? 1 : 0),
                nowTicks,
                lastProbeTicks,
                frequency);
            if (result is not (0 or 1))
                return false;
            mayProbe = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }


}
