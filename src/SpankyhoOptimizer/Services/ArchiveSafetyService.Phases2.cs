using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ArchiveSafetyService
{

    private static void ValidateListedEntryPhase(string[] parts)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            // tar commonly prefixes root-relative members with "./".
            if (i == 0 && part == ".") continue;
            if (part == ".." || part == "." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => c < 32 || c is ':' or '<' or '>' or '"' or '|' or '?' or '*'))
                throw new InvalidDataException("Archiv obsahuje nebezpečný název: " + part);

            string device = part.Split('.')[0];
            if (device.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                device.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                (device.Length == 4 &&
                 ((device.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                   device.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                  // Win32 reserves COM/LPT aliases with superscript 1, 2 and 3 too.
                  device[3] is (>= '1' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3')))
                throw new InvalidDataException("Archiv obsahuje rezervovaný název Windows: " + part);
        }
    }
}
