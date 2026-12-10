using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class SystemInfoService
{

    private static HardwareIdentity BuildHardwareIdentityPhase(string cpu, string motherboard, string ramHardware, System.Collections.Generic.IReadOnlyList<(string Kind, string[] Fields)>? inventory)
    {
        if (inventory is null)
        {
            LogService.Error("hardware", "Native SMBIOS hardware identity snapshot unavailable");
        }
        else
        {
            var modules = new List<RamModuleInfo>();
            ulong installedTotalBytes = 0;
            foreach (var (kind, fields) in inventory)
            {
                if (kind == "T")
                {
                    // Fallback row from GetPhysicallyInstalledSystemMemory: total only,
                    // because this device exposes no SMBIOS type-17 records.
                    _ = ulong.TryParse(fields[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out installedTotalBytes);
                }
                else if (kind == "B")
                {
                    string candidate = FormatMotherboard(fields[0], fields[1]);
                    if (!candidate.Equals("Základní deska neuvedena", StringComparison.Ordinal)) motherboard = candidate;
                }
                else if (ulong.TryParse(fields[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out ulong capacity) &&
                         uint.TryParse(fields[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out uint speed) &&
                         uint.TryParse(fields[2], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out uint configured) &&
                         ushort.TryParse(fields[3], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out ushort memoryType))
                {
                    modules.Add(new RamModuleInfo(capacity, speed, configured, memoryType,
                        CleanText(fields[4]), CleanText(fields[5])));
                }
            }
            if (modules.Count > 0) ramHardware = FormatRamHardware(modules);
            else if (installedTotalBytes >= 1024UL * 1024 * 1024)
                ramHardware = $"{installedTotalBytes / (1024UL * 1024 * 1024)}{InstalledMemoryTotalSuffix}";
        }

        LogService.Info("hardware", $"HARDWARE_IDENTITY cpu={cpu} board={motherboard} ram={ramHardware}");
        return new HardwareIdentity(cpu, motherboard, ramHardware);
    }
}
