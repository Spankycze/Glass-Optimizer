using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryValidatePowerShellSyntaxPhase(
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
}

