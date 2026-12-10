using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GameReadyCompatibilityService
{

    private static Finding CheckPagefilePhase(bool auto, string[] entries, int totalSize, int totalUsed, string drive)
    {
        foreach (string entry in entries)
        {
            int colon = entry.LastIndexOf(": ", StringComparison.Ordinal);
            int slash = entry.IndexOf('/', colon + 2);
            int mb = entry.LastIndexOf(" MB", StringComparison.Ordinal);
            if (colon < 0 || slash < 0 || mb <= slash) continue;
            if (!int.TryParse(entry[(colon + 2)..slash], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int used) ||
                !int.TryParse(entry[(slash + 1)..mb], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int allocated)) continue;
            totalUsed = checked(totalUsed + used);
            totalSize = checked(totalSize + allocated);
            if (drive.Length == 0 && colon >= 2 && entry[1] == ':') drive = entry[..2].ToUpperInvariant();
        }
        string mode = auto ? "Windows spravuje velikost" : "Vlastní správa velikosti";
        string state = entries.Length > 0 ? "Aktivní" : "Nevykázaný";
        string use = entries.Length > 0
            ? "Aktivní soubor: " + entries.Length + (drive.Length > 0 ? " • " + drive : "") +
              " • alokováno " + totalSize + " MiB • použito " + totalUsed + " MiB."
            : "WMI nevrátilo aktivní stránkovací soubor; neznamená to samo o sobě systémovou chybu.";
        return new Finding("Stránkovací soubor", state,
            mode + ". " + use + " Neměň velikost automaticky; vypnutí může snížit dostupný commit limit.",
            NeedsAttention: false);
    }
}
