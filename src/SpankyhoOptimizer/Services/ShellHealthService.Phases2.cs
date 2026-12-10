using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShellHealthService
{

    private static void AnalyzeUserPathPhase(List<ShellHealthFinding> list, string[] entries, System.Collections.Generic.HashSet<string> seen)
    {
        int duplicates = 0;
        int empty = 0;
        int missing = 0;

        foreach (string entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry)) { empty++; continue; }
            string normalized = NormalizePathEntry(entry);
            if (!seen.Add(normalized)) duplicates++;
            string expanded = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
            if (!Directory.Exists(expanded)) missing++;
        }

        if (duplicates > 0 || empty > 0)
            list.Add(new ShellHealthFinding(
                "PATH", "Warning",
                $"User PATH: duplicity {duplicates}, prázdné položky {empty}.",
                true));
        if (missing > 0)
            list.Add(new ShellHealthFinding(
                "PATH", "Info",
                $"User PATH obsahuje {missing} aktuálně neexistujících cest; nemažu je automaticky.",
                false));
    }
}
