using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class UsbHidInventoryService
{

    private static (int total, int enabled) ReadRegistryPowerStatePhase()
    {
        int total = 0;
        int enabled = 0;
        foreach (string rootPath in new[]
                 {
                     @"SYSTEM\CurrentControlSet\Enum\USB",
                     @"SYSTEM\CurrentControlSet\Enum\USBSTOR",
                     @"SYSTEM\CurrentControlSet\Enum\HID"
                 })
        {
            using var rootKey = Registry.LocalMachine.OpenSubKey(rootPath);
            if (rootKey == null) continue;
            foreach (string a in rootKey.GetSubKeyNames())
            {
                using var aKey = rootKey.OpenSubKey(a);
                if (aKey == null) continue;
                foreach (string b in aKey.GetSubKeyNames())
                {
                    try
                    {
                        // Opening from the parent handle resolves one path segment per
                        // leaf instead of re-walking HKLM for every device instance.
                        using var dp = aKey.OpenSubKey(b + "\\Device Parameters");
                        if (dp == null) continue;

                        bool hasAny = false;
                        bool anyEnabled = false;
                        foreach (string valueName in new[]
                                 {
                                     "EnhancedPowerManagementEnabled",
                                     "SelectiveSuspendEnabled",
                                     "DeviceSelectiveSuspended"
                                 })
                        {
                            object? raw = dp.GetValue(valueName);
                            if (raw == null) continue;
                            hasAny = true;
                            try
                            {
                                if (Convert.ToInt32(raw, CultureInfo.InvariantCulture) != 0)
                                    anyEnabled = true;
                            }
                            catch { }
                        }

                        if (!hasAny) continue;
                        total++;
                        if (anyEnabled) enabled++;
                    }
                    catch { }
                }
            }
        }

        return (total, enabled);
    }
}

