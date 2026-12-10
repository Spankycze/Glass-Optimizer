using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanStateService
{
    public static void InvalidateCache()
    {
        lock (CacheGate)
        {
            _cache = null;
            _cacheAt = default;
            _inFlight = null;
            _generation++;
        }
    }

    public static async Task<PowerPlanSnapshot> ReadAsync(CancellationToken token = default, bool forceRefresh = false)
    {
        if (forceRefresh) InvalidateCache();

        lock (CacheGate)
        {
            if (CacheFreshAt(DateTime.UtcNow)) return _cache;
        }

        Task<PowerPlanSnapshot> task;
        lock (CacheGate)
        {
            if (CacheFreshAt(DateTime.UtcNow)) return _cache;
            if (_inFlight == null)
            {
                int generation = _generation;
                var created = Task.Run(() => LoadFreshAsync(generation));
                _inFlight = created;
                task = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (CacheGate)
                        if (ReferenceEquals(_inFlight, created)) _inFlight = null;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                task = _inFlight;
            }
        }

        return await task.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task<PowerPlanSnapshot> LoadFreshAsync(int generation)
    {
        return await LoadFreshAsyncPhase(generation);
    }

    private static SchemeIndex ReadSchemeIndexNative(string targetName)
    {
        var schemes = RustNativeCore.TryGetPowerSchemeSnapshot();
        if (schemes is null)
            return new SchemeIndex(false, null, "Aktivní power plán", new List<string>());
        var activeSchemes = schemes.Where(x => x.Active).ToArray();
        if (activeSchemes.Length != 1)
            return new SchemeIndex(false, null, "Aktivní power plán", new List<string>());
        var active = activeSchemes[0];
        var named = schemes.Where(x => x.Name.Contains(targetName, StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Guid.ToString("D")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new SchemeIndex(true, active.Guid.ToString("D"),
            string.IsNullOrWhiteSpace(active.Name) ? "Aktivní power plán" : active.Name, named);
    }

    private static Dictionary<(Guid Subgroup, Guid Setting), int> ReadActiveAcValuesNative(string? activeGuid)
    {
        var map = new Dictionary<(Guid Subgroup, Guid Setting), int>(Definitions.Length);
        if (!Guid.TryParse(activeGuid, out Guid scheme) || !RustNativeCore.IsAvailable)
            return map;
        foreach (var def in Definitions)
        {
            if (map.ContainsKey(def.PowerKey)) continue;
            if (RustNativeCore.TryReadAcPowerValueIndex(scheme, def.PowerKey.Subgroup, def.PowerKey.Setting, out uint value) &&
                value <= int.MaxValue)
                map[def.PowerKey] = (int)value;
        }
        return map;
    }

    private static string FormatValue(string id, int? value)
    {
        if (RustNativeCore.TryFormatPowerValue(id, value, out string native)) return native;
        if (value is null) return "Nedostupné";
        return id switch
        {
            "cpu-min" or "cpu-max" or "core-park-min" or "core-park-max" or "core-park" or "perf-inc-threshold" or "perf-dec-threshold" or "latency-unpark" or "latency-perf" or "idle-promote" or "idle-demote" => value + " %",
            "boost" => value == 4 ? "Efficient Aggressive" : value == 2 ? "Aggressive" : "Hodnota " + value,
            "epp" or "latency-epp" or "epp-zero" => value.ToString(),
            "cppc-autonomous" => value == 1 ? "Enabled" : "Disabled",
            "perf-inc-policy" => value == 2 ? "Rocket" : value == 0 ? "Ideal" : value == 1 ? "Single" : "Policy " + value,
            "perf-dec-policy" => value == 0 ? "Ideal" : value == 2 ? "Rocket" : value == 1 ? "Single" : "Policy " + value,
            "perf-check" => value + " ms",
            "core-park-inc-policy" => value == 2 ? "All possible cores" : "Policy " + value,
            "core-park-dec-policy" => value == 0 ? "Ideal cores" : "Policy " + value,
            "core-park-inc-time" or "core-park-dec-time" => value + " interval",
            "duty-cycling" => value == 0 ? "Disabled" : "Enabled",
            "cpu-idle" => value == 0 ? "Enabled" : "Disabled",
            "cooling" => value == 1 ? "Active" : "Passive",
            "aspm" => value == 0 ? "Off" : "Power saving",
            "disk" or "display" or "sleep" or "hibernate" => value == 0 ? "Never" : value + " s",
            "wake-timers" => value == 2 ? "Important only" : value == 1 ? "Enabled" : "Disabled",
            "hybrid-sleep" or "away-mode" => value == 0 ? "Off" : "On",
            "usb" => value == 0 ? "Disabled" : "Enabled",
            "wifi" => value == 0 ? "Maximum Performance" : "Power saving " + value,
            "video-bias" => value == 1 ? "Performance" : "Power saving",
            "video-mode" => value == 0 ? "Optimize quality" : value == 1 ? "Balanced" : "Power saving",
            "boost-aggressive" => value == 2 ? "Aggressive" : value == 4 ? "Efficient Aggressive" : "Hodnota " + value,
            _ => value.ToString()
        };
    }
}
