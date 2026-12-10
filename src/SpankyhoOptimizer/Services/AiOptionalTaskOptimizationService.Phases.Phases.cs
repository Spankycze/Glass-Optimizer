using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiOptionalTaskOptimizationService
{

    private string? TickOptionalTaskDisablePhasePhase(IReadOnlyList<string> allowed, IReadOnlyDictionary<string, TaskRuntimeState> states, DateTime utcNow, CancellationToken token)
    {
        // Only reversible, optional, originally enabled Windows tasks
        // with no current or imminent scheduled activity may be stopped.
        // One mutation per pass; do not swamp Task Scheduler at startup.
        foreach (string path in allowed)
        {
            token.ThrowIfCancellationRequested();
            if (!path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase) ||
                !TaskSafetyService.CanDisable(path))
                continue;
            if (!states.TryGetValue(path, out var live))
                continue;
            if (_owned.TryGetValue(path, out var prior))
            {
                if (prior.Suppressed)
                    continue;
                if (!prior.Applied)
                {
                    // Interrupted after the durable intent, before write:
                    // if still enabled retry; if disabled confirm ownership.
                    if (!live.Enabled)
                    {
                        _owned[path] = prior with { Applied = true };
                        SaveJournal();
                        return "Scheduled task state recovered: " + path;
                    }
                }
                else if (live.Enabled)
                {
                    // External re-enable is demand: never fight the user.
                    _owned[path] = prior with { Suppressed = true };
                    SaveJournal();
                    continue;
                }
                else continue;
            }
            if (!live.Enabled || live.Running ||
                (live.NextRunUtc is DateTime next &&
                 next >= utcNow.AddMinutes(-1) &&
                 next <= utcNow.AddMinutes(45)))
                continue;
            if (AiPerformanceExperimentCoordinator.IsActive)
                break;
            // This is a durable ownership write BEFORE Task Scheduler COM.
            if (!_owned.ContainsKey(path))
            {
                _owned[path] = new Ownership(Applied: false, Suppressed: false);
                SaveJournal();
            }
            TaskSchedulerComService.SetEnabled(path, false, token);
            if (TaskSchedulerComService.GetRuntimeState(path, token).Enabled)
                throw new IOException("Task Scheduler opt-out read-back failed");
            _owned[path] = new Ownership(Applied: true, Suppressed: false);
            SaveJournal();
            LastError = "";
            return "Optional scheduled task disabled: " + path;
        }
        LastError = "";
        return null;
    }
}

