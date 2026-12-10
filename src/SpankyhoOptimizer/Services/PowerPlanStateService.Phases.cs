using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanStateService
{

    private static bool TryPrewarmRegistrySnapshotPhase(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (CacheGate)
        {
            if (CacheFreshAt(DateTime.UtcNow)) return true;
            if (_inFlight != null && !_inFlight.IsCompleted) return false;
        }

        int generation;
        lock (CacheGate) generation = _generation;

        var adaptive = PerformanceProfilesService.GetAdaptivePowerProfile();
        int usb = adaptive.Mobile ? 1 : 0;
        var schemeIndex = ReadSchemeIndexNative("Spankyho Performance");
        if (!schemeIndex.Success || string.IsNullOrWhiteSpace(schemeIndex.ActiveGuid)) return false;

        var values = ReadActiveAcValuesNative(schemeIndex.ActiveGuid);
        if (values.Count == 0) return false;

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
            if (!values.TryGetValue(def.PowerKey, out int current))
                return false;
            states.Add(new PowerSettingState(def.Id, def.Title, def.Description, def.Group, def.Setting,
                current, recommended, FormatValue(def.Id, current), FormatValue(def.Id, recommended)));
        }

        var snapshot = new PowerPlanSnapshot(
            schemeIndex.ActivePlanName,
            schemeIndex.ActiveGuid,
            schemeIndex.NamedPlanGuids.FirstOrDefault(),
            Math.Max(0, schemeIndex.NamedPlanGuids.Count - 1),
            states);

        lock (CacheGate)
        {
            if (generation != _generation) return false;
            _cache = snapshot;
            _cacheAt = DateTime.UtcNow;
        }
        LogService.Info("performance", $"POWER_REGISTRY_PREWARM settings={snapshot.Settings.Count} active={snapshot.ActiveGuid}");
        return true;
    }
}

