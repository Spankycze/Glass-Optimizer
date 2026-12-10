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

    public static async Task<TweakPreflightReport> ValidateAsyncPhase(TweakDefinition[] dirty, CancellationToken token)
    {
        var perf = Stopwatch.StartNew();
        var issues = new List<TweakPreflightIssue>();
        if (dirty.Length == 0) return new(true, issues);
        bool admin = Administrator.Value;
        long adminMs = perf.ElapsedMilliseconds;
        issues.AddRange(FindBatchConflicts(dirty, token));
        if (issues.Any(x => x.Severity == "Block"))
            return new(false, issues);
        var map = dirty.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        long mapMs = perf.ElapsedMilliseconds - adminMs;
        HardwareSnapshot? hardware = null;
        if (dirty.Any(x => !string.Equals(x.HardwareScope, "Any", StringComparison.OrdinalIgnoreCase)))
            hardware = await HardwareSnapshotService.GetAsync(false, token);
        long hardwareMs = perf.ElapsedMilliseconds - adminMs - mapMs;
        long loopStart = perf.ElapsedMilliseconds;

        foreach (var tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (tweak.RequiresAdmin && !admin)
                issues.Add(new(tweak.Id, tweak.Name, "Warn", "Při použití změny bude vyžádáno potvrzení UAC."));
            var version = TweakVersionMatrixService.Check(tweak);
            if (!version.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", version.Message));
            else if (!version.Tested)
                issues.Add(new(tweak.Id, tweak.Name, "Warn", version.Message));
            var compatibility = TweakCompatibilityService.CheckWithSnapshot(tweak, hardware);
            if (!compatibility.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", compatibility.Reason));

            if (!tweak.Pending) continue;
            foreach (string required in tweak.RequiresTweaks)
            {
                if (!map.TryGetValue(required, out var dep) || !dep.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block", $"Vyžaduje aktivní tweak {required}."));
            }
            foreach (string conflict in tweak.ConflictsWithTweaks)
            {
                if (map.TryGetValue(conflict, out var other) && other.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block", $"Konflikt s tweakem {conflict}."));
            }
        }
        long loopMs = perf.ElapsedMilliseconds - loopStart;
        long depsStart = perf.ElapsedMilliseconds;
        issues.AddRange(TweakDependencyRulesService.Evaluate(map));
        long depsMs = perf.ElapsedMilliseconds - depsStart;
        bool canApply = issues.All(x => !x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase));
        LogService.Info("performance", $"PREFLIGHT_PHASE count={dirty.Length} adminMs={adminMs} mapMs={mapMs} hardwareMs={hardwareMs} loopMs={loopMs} depsMs={depsMs} totalMs={perf.ElapsedMilliseconds}");
        return new(canApply, issues);
    }
}

