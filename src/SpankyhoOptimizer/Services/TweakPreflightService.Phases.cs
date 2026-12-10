using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakPreflightService
{

    private static bool TryFindBatchConflictsNativePhase(
        IReadOnlyList<TweakDefinition> dirty,
        CancellationToken token,
        out List<TweakPreflightIssue> issues)
    {
        issues = new List<TweakPreflightIssue>();
        if (dirty.Count == 0)
            return true;

        var sb = new StringBuilder(dirty.Count * 64);
        for (int i = 0; i < dirty.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition? tweak = dirty[i];
            string id = tweak?.Id ?? string.Empty;
            string hive = tweak?.RegistryHive is { } h
                ? ((int)h).ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            string regPath = tweak?.RegistryPath ?? string.Empty;
            string regValue = tweak?.RegistryValueName ?? string.Empty;
            if (ContainsControlDelimiter(id) || ContainsControlDelimiter(regPath) || ContainsControlDelimiter(regValue))
                return false;
            sb.Append(id).Append('\t').Append(hive).Append('\t')
                .Append(regPath).Append('\t').Append(regValue).Append('\n');
        }

        if (!RustNativeCore.TryFindTweakBatchConflicts(sb.ToString(), out string output))
            return false;

        if (output.Length == 0)
            return true;

        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ||
                idx < 0 || idx >= dirty.Count)
                return false;

            TweakDefinition? tweak = dirty[idx];
            switch (parts[0])
            {
                case "E":
                    issues.Add(new("", "Neplatný tweak", "Block",
                        "Prázdná identita tweaku; dávka nebyla spuštěna."));
                    break;
                case "D":
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak", "Block",
                        "Duplicitní identita tweaku v dávce; před použitím zkontroluj výběr."));
                    break;
                case "R":
                    if (parts.Length < 3 ||
                        !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ownerIdx) ||
                        ownerIdx < 0 || ownerIdx >= dirty.Count)
                        return false;
                    TweakDefinition? previous = dirty[ownerIdx];
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak", "Block",
                        $"Duplicitní cíl registru jako {previous?.Id ?? ""}; změny zablokovány."));
                    break;
                default:
                    return false;
            }
        }
        return true;
    }
}

