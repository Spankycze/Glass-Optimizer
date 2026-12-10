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
        modules = null;
        if (rawOutput is null || !IsAvailable || Version < PowerShellCenterRulesAbi)
            return false;
        try
        {
            byte[] input = Encoding.UTF8.GetBytes(rawOutput);
            byte[] buffer = new byte[2048];
            nint written = spanky_ps_parse_module_inventory_utf8(
                input, (nuint)input.Length, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 2 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_ps_parse_module_inventory_utf8(
                    input, (nuint)input.Length, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;

            var list = new List<PowerShellModuleStatus>();
            if (written > 0)
            {
                string formatted = Encoding.UTF8.GetString(buffer, 0, (int)written);
                foreach (string row in formatted.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] cols = row.Split('\t');
                    if (cols.Length != 3)
                        return false;
                    list.Add(new PowerShellModuleStatus(cols[0], cols[1], cols[2] == "1"));
                }
            }
            modules = list;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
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

    internal static bool TryStripFastStartupPowerShellProfile(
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
