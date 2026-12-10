using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryUpsertPowerShellProfileLinePhase(
        string existing,
        string tag,
        string line,
        out bool changed,
        out string updatedContent)
    {
        changed = false;
        updatedContent = string.Empty;
        if (existing is null || string.IsNullOrEmpty(tag) || line is null ||
            !IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            byte[] input = Encoding.UTF8.GetBytes(existing);
            byte[] buffer = new byte[Math.Max(1024, input.Length + line.Length + tag.Length + 64)];
            nint written = spanky_ps_upsert_profile_line_utf8(
                input, (nuint)input.Length, tag, line, buffer, (nuint)buffer.Length, out byte changedFlag);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 4 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_upsert_profile_line_utf8(
                    input, (nuint)input.Length, tag, line, buffer, (nuint)buffer.Length, out changedFlag);
            }
            if (written < 0)
                return false;
            changed = changedFlag != 0;
            updatedContent = changed && written > 0
                ? Encoding.UTF8.GetString(buffer, 0, (int)written)
                : string.Empty;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

