using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TryParsePowerShellModuleInventory(
        string rawOutput,
        out List<PowerShellModuleStatus>? modules)
    {
        return TryParsePowerShellModuleInventoryPhase(rawOutput, out modules);
    }

    internal static bool TryBuildOhMyPoshCommand(string? themePath, out string command)
    {
        command = string.Empty;
        if (!IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[512];
            nint written = spanky_ps_build_oh_my_posh_command_utf8(themePath, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 64 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_build_oh_my_posh_command_utf8(themePath, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            command = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryBuildDeferredPowerShellProfileLine(string command, out string profileLine)
    {
        profileLine = string.Empty;
        if (command is null || !IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[1024];
            nint written = spanky_ps_build_deferred_profile_line_utf8(command, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 256 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_build_deferred_profile_line_utf8(command, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            profileLine = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryUpsertPowerShellProfileLine(
        string existing,
        string tag,
        string line,
        out bool changed,
        out string updatedContent)
    {
        return TryUpsertPowerShellProfileLinePhase(existing, tag, line, out changed, out updatedContent);
    }

    internal static bool TryStripFastStartupPowerShellProfile(
        string profileText,
        out int removedCount,
        out string updatedContent)
    {
        return TryStripFastStartupPowerShellProfilePhase(profileText, out removedCount, out updatedContent);
    }

    internal static bool TryClassifyWinGetExit(bool success, int exitCode, bool isInstall, out bool isOk)
    {
        isOk = false;
        if (!IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            int rc = spanky_ps_classify_winget_exit(
                (byte)(success ? 1 : 0),
                exitCode,
                (byte)(isInstall ? 1 : 0));
            if (rc < 0)
                return false;
            isOk = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryClassifyWinGetAvailability(string? text, bool isNativeVersion, out bool available)
    {
        available = false;
        if (!IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            int rc = spanky_ps_classify_winget_availability(text, (byte)(isNativeVersion ? 1 : 0));
            if (rc < 0)
                return false;
            available = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
