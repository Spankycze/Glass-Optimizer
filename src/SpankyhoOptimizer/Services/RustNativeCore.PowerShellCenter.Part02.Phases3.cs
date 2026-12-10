using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryStripFastStartupPowerShellProfilePhase(
        string profileText,
        out int removedCount,
        out string updatedContent)
    {
        removedCount = 0;
        updatedContent = string.Empty;
        if (profileText is null || !IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            byte[] input = Encoding.UTF8.GetBytes(profileText);
            byte[] buffer = new byte[Math.Max(1024, input.Length + 16)];
            nint written = spanky_ps_strip_fast_startup_profile_utf8(
                input, (nuint)input.Length, buffer, (nuint)buffer.Length, out int removed);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 4 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_strip_fast_startup_profile_utf8(
                    input, (nuint)input.Length, buffer, (nuint)buffer.Length, out removed);
            }
            if (written < 0)
                return false;
            removedCount = removed;
            updatedContent = removed > 0 && written > 0
                ? Encoding.UTF8.GetString(buffer, 0, (int)written)
                : string.Empty;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

