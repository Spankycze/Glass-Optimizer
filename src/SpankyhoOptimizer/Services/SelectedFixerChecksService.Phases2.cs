using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class SelectedFixerChecksService
{

    private static Result CheckBluetoothPhase(string support)
    {
        return support switch
        {
            "Disabled" => new(Bluetooth, "Bluetooth", "Volitelné", false,
                "Bluetooth Support Service je vypnutá.", "Pokud Bluetooth používáš, otevři Nastavení → Bluetooth a zařízení a prověř ovladač."),
            "Missing" => new(Bluetooth, "Bluetooth", "Nedostupné", false,
                "Systém nemá dostupnou službu Bluetooth Support.", "Ověř, zda má počítač Bluetooth adaptér."),
            "Unknown" => new(Bluetooth, "Bluetooth", "Nezjištěno", false,
                "Službu Bluetooth nelze přečíst.", "Ověř Bluetooth v Nastavení Windows."),
            _ => new(Bluetooth, "Bluetooth", "Připraveno", false,
                "Bluetooth Support Service: " + support,
                "Pokud zařízení nefunguje, ověř párování a stav ovladače v Nastavení Windows.")
        };
    }
}
