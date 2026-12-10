using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NativeNicTuningService
{

    private static string DisableRealtekGreenEthernetNoRestartPhase(CancellationToken token, string name, string description, NicProperty? prop)
    {
        if (!prop.RegistryValues.SequenceEqual(["1"], StringComparer.Ordinal))
            throw new InvalidOperationException("Neznámá původní hodnota driveru. Nic nebylo změněno.");
        string targetDisplay = SelectGreenEthernetDisabledDisplayValue(
            prop.ValidDisplayValues, prop.ValidRegistryValues);
        string operationId = Guid.NewGuid().ToString("N");
        // A failed Prepared record blocks the driver mutation.
        WriteGreenEthernetJournalEntry(operationId, "Prepared", name, description,
            prop.RegistryKeyword, prop.RegistryValues[0]);
        token.ThrowIfCancellationRequested();
        // Resolve the actual driver's localized display value for RegistryValue=0.
        // This operation uses -NoRestart; no adapter reset is requested.
        ApplyAdvancedPropertyWithCmdlet(name, prop.DisplayName, targetDisplay, token);
        InvalidateAdvancedPropertyCache();
        var confirmed = ReadAdvancedProperties(name)
            .Where(x => string.Equals(x.RegistryKeyword, "EnableGreenEthernet", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (confirmed.Length != 1 ||
            !confirmed[0].RegistryValues.SequenceEqual(["0"], StringComparer.Ordinal))
            throw new InvalidOperationException("Ovladač nepotvrdil Green Ethernet=0. Restart adaptéru nebyl proveden.");
        try
        {
            WriteGreenEthernetJournalEntry(operationId, "Applied", name, description,
                prop.RegistryKeyword, prop.RegistryValues[0]);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            LogService.Error("default-guard",
                "Green Ethernet=0 was verified but journal Applied receipt could not be saved", ex);
        }
        return name + ": Green Ethernet = Disabled (0); adaptér nebyl restartován.";
    }
}
