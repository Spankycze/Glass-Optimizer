using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanStateService
{

    private static async Task<PowerPlanSnapshot> LoadFreshAsyncPhase(int generation)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var adaptive = PerformanceProfilesService.GetAdaptivePowerProfile();
        int usb = adaptive.Mobile ? 1 : 0;

        var schemeIndex = ReadSchemeIndexNative("Spankyho Performance");
        string? activeGuid = schemeIndex.ActiveGuid;
        string activePlanName = schemeIndex.ActivePlanName;
        List<string> named = schemeIndex.NamedPlanGuids;
        string planSource = schemeIndex.Success ? "native-core" : "unavailable";

        if (!schemeIndex.Success)
            return new PowerPlanSnapshot(activePlanName, null, null, 0,
                Definitions.Select(def => new PowerSettingState(def.Id, def.Title, def.Description,
                    def.Group, def.Setting, null, def.Recommended, "Neznámé", FormatValue(def.Id, def.Recommended))).ToArray());

        var values = ReadActiveAcValuesNative(activeGuid);
        var states = new List<PowerSettingState>(Definitions.Length);
        foreach (var def in Definitions)
        {
            int recommended = def.Id switch
            {
                "epp" => adaptive.Epp,
                "usb" => usb,
                "perf-inc-threshold" => adaptive.IncThreshold,
                "perf-dec-policy" => adaptive.DecPolicy,
                "perf-dec-threshold" => adaptive.DecThreshold,
                "perf-check" => adaptive.PerfCheckMs,
                "core-park-min" => adaptive.CoreMin,
                _ => def.Recommended
            };
            int? current = values.TryGetValue(def.PowerKey, out int currentRaw) ? currentRaw : null;
            states.Add(new PowerSettingState(def.Id, def.Title, def.Description, def.Group, def.Setting,
                current, recommended, FormatValue(def.Id, current), FormatValue(def.Id, recommended)));
        }

        var snapshot = new PowerPlanSnapshot(activePlanName, activeGuid, named.FirstOrDefault(), Math.Max(0, named.Count - 1), states);
        bool publish;
        lock (CacheGate)
        {
            publish = generation == _generation;
            if (publish)
            {
                _cache = snapshot;
                _cacheAt = DateTime.UtcNow;
            }
        }
        sw.Stop();
        LogService.Info("power", $"POWER_SNAPSHOT_FRESH ms={sw.Elapsed.TotalMilliseconds:0.0} source={planSource} active={snapshot.ActiveGuid ?? "none"} spanky={snapshot.SpankyPlanGuid ?? "none"} duplicates={snapshot.SpankyDuplicateCount}");
        return snapshot;
    }
}

