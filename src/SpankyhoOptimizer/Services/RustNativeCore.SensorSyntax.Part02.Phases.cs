using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryClassifyPwshParseOutputPhase(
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
}

