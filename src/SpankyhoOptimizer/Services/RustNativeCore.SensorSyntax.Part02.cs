using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryNvapiParsePstatesUtilization(
        int nvapiStatus,
        nint buffer,
        int bufferBytes,
        out bool valid,
        out int percent)
    {
        valid = false;
        percent = 0;
        if (bufferBytes < 0 || !IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_nvapi_parse_pstates_utilization(
                nvapiStatus,
                buffer,
                (nuint)bufferBytes,
                out int parsed);
            if (result is not (0 or 1))
                return false;
            valid = result == 1;
            percent = parsed;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryNvapiParseThermalTemperature(
        int nvapiStatus,
        nint buffer,
        int bufferBytes,
        out bool valid,
        out int celsius)
    {
        valid = false;
        celsius = 0;
        if (bufferBytes < 0 || !IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_nvapi_parse_thermal_temperature(
                nvapiStatus,
                buffer,
                (nuint)bufferBytes,
                out int parsed);
            if (result is not (0 or 1))
                return false;
            valid = result == 1;
            celsius = parsed;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryNvapiRecordFailure(
        int currentFailures,
        out bool shouldRetire,
        out int nextFailures)
    {
        shouldRetire = false;
        nextFailures = currentFailures;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_nvapi_record_failure(currentFailures, out int next);
            if (result is not (0 or 1))
                return false;
            shouldRetire = result == 1;
            nextFailures = next;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryNvapiValidateAbiPolicy(
        int bufferBytes,
        int pstatesBytes,
        int pstatesVersion,
        int thermalBytes,
        int thermalVersion,
        out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            int result = spanky_nvapi_validate_abi_policy(
                bufferBytes,
                pstatesBytes,
                pstatesVersion,
                thermalBytes,
                thermalVersion);
            if (result is not (0 or 1))
                return false;
            valid = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryValidatePowerShellSyntax(
        byte[] scriptUtf8,
        out int status,
        out uint errorLine,
        out uint tokenCount,
        out string? errorMessage)
    {
        status = PsSyntaxOk;
        errorLine = 0;
        tokenCount = 0;
        errorMessage = null;
        if (scriptUtf8 is null || !IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[256];
            nint written = spanky_ps_validate_syntax_utf8(
                scriptUtf8,
                (nuint)scriptUtf8.Length,
                buffer,
                (nuint)buffer.Length,
                out status,
                out errorLine,
                out tokenCount);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 64 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_validate_syntax_utf8(
                    scriptUtf8,
                    (nuint)scriptUtf8.Length,
                    buffer,
                    (nuint)buffer.Length,
                    out status,
                    out errorLine,
                    out tokenCount);
            }
            if (written < 0)
                return false;
            errorMessage = written == 0 ? null : Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryClassifyPwshParseOutput(
        bool success,
        string stdout,
        string stderr,
        out int status,
        out string? errorMessage)
    {
        status = PsPwshParseOk;
        errorMessage = null;
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            byte[] stdoutBytes = string.IsNullOrEmpty(stdout) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(stdout);
            byte[] stderrBytes = string.IsNullOrEmpty(stderr) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(stderr);
            byte[] buffer = new byte[512];
            nint written = spanky_ps_classify_pwsh_parse_output_utf8(
                (byte)(success ? 1 : 0),
                stdoutBytes,
                (nuint)stdoutBytes.Length,
                stderrBytes,
                (nuint)stderrBytes.Length,
                buffer,
                (nuint)buffer.Length,
                out status);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 512 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_classify_pwsh_parse_output_utf8(
                    (byte)(success ? 1 : 0),
                    stdoutBytes,
                    (nuint)stdoutBytes.Length,
                    stderrBytes,
                    (nuint)stderrBytes.Length,
                    buffer,
                    (nuint)buffer.Length,
                    out status);
            }
            if (written < 0)
                return false;
            errorMessage = written == 0 ? null : Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryExtractPathCandidates(
        string? pathEnv,
        string fileName,
        out List<string> candidates)
    {
        candidates = new List<string>();
        if (!IsAvailable || Version < SensorSyntaxRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[4096];
            nint written = spanky_ps_extract_path_candidates_utf8(
                pathEnv,
                fileName,
                buffer,
                (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 512 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_extract_path_candidates_utf8(
                    pathEnv,
                    fileName,
                    buffer,
                    (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            if (written > 0)
            {
                string joined = Encoding.UTF8.GetString(buffer, 0, (int)written);
                foreach (string line in joined.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    candidates.Add(line);
            }
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
