using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    private static string? ScanExecutableTextPhase(string expanded, string candidate)
    {
        if (expanded.StartsWith('"'))
        {
            int closing = expanded.IndexOf('"', 1);
            if (closing <= 1 || (closing + 1 < expanded.Length &&
                !char.IsWhiteSpace(expanded[closing + 1])))
                return null;
            candidate = expanded[1..closing];
        }
        else
        {
            // Windows Run commands sometimes contain unquoted Program Files
            // paths followed by arguments. Find the actual .exe boundary
            // instead of truncating the path at its first space.
            int ending = 0;
            do
            {
                ending = expanded.IndexOf(".exe", ending, StringComparison.OrdinalIgnoreCase);
                if (ending < 0) return null;
                int after = ending + 4;
                if (after == expanded.Length || char.IsWhiteSpace(expanded[after]))
                {
                    candidate = expanded[..after];
                    break;
                }
                ending = after;
            } while (true);
        }
        return candidate;
    }
}
