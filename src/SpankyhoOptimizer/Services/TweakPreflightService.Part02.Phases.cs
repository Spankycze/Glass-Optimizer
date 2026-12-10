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

    private static bool TryFindDependencyBlocksParsePhase(string output, IReadOnlyList<TweakDefinition> dirty, Dictionary<string, TweakDefinition> map, bool allUniqueValid, out List<TweakPreflightIssue> issues)
    {
        issues = new List<TweakPreflightIssue>();
        bool hadIdError = false;
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 2 ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ||
                idx < 0 || idx >= dirty.Count)
                return false;

            TweakDefinition? tweak = dirty[idx];
            switch (parts[0])
            {
                case "I":
                    hadIdError = true;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", "Neplatná nebo duplicitní identita v dávce."));
                    break;
                case "Q":
                    if (parts.Length < 3) return false;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", $"Vyžaduje aktivní tweak {parts[2]}."));
                    break;
                case "C":
                    if (parts.Length < 3) return false;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", $"Konflikt s tweakem {parts[2]}."));
                    break;
                default:
                    return false;
            }
        }

        if (hadIdError || !allUniqueValid)
            return true;

        issues.AddRange(TweakDependencyRulesService.Evaluate(map)
            .Where(issue => issue.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)));
        return true;
    }
}

