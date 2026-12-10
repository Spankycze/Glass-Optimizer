using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    internal static DuplicatePowerPlanCleanupPlan BuildDuplicatePowerPlanCleanupPlanPhase(string? listOutput, Guid active, System.Collections.Generic.List<string> guids, bool activeListed)
    {
        foreach (string line in (listOutput ?? "").Split(
                     LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryParsePowerSchemeInventoryRow(line, out Guid candidate, out string label))
                continue;
            if (candidate == active) activeListed = true;
            if (candidate == Guid.Empty ||
                !string.Equals(label, PerformancePlanName, StringComparison.OrdinalIgnoreCase))
                continue;
            string candidateGuid = candidate.ToString("D");
            if (!guids.Contains(candidateGuid, StringComparer.OrdinalIgnoreCase))
                guids.Add(candidateGuid);
        }
        if (!activeListed)
            throw new InvalidOperationException(
                "Seznam napájecích plánů neobsahuje aktivní GUID; čištění duplicit bylo zablokováno.");

        return ComposeCleanupPlan(active, guids);
    }
}
