using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryParsePowerShellModuleInventoryPhase(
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
}

