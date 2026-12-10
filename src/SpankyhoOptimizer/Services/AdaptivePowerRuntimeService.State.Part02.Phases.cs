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

public sealed partial class AdaptivePowerRuntimeService
{

    private static async Task<int> EnsureBaseSettingsAsyncPhase(
        string guid, AdaptiveRampTargets ramp, CancellationToken token)
    {
        // The entire 14-setting self-heal, ownership journal and final plan
        // refresh must be one exclusive transaction. Otherwise the UI or
        // another RuntimeHost could restore EPP/Boost halfway through it.
        return await RunBasePowerRepairTransactionAsync(
            AiPowerPath,
            async ct =>
            {
                int repaired = 0;
                var adaptive = AdaptiveProfileSnapshot.Value;
                foreach (var item in BasePowerSettings)
                {
                    ct.ThrowIfCancellationRequested();
                    int desired = item.Name switch
                    {
                        "core-min" => ramp.CoreMin,
                        "perf-dec-policy" => adaptive.DecPolicy,
                        // Náběhové páky se léčí na cíle aktuálního režimu, ne na
                        // základ profilu: jinak by self-heal každých pár minut
                        // smazal, čeho docílilo přepnutí režimu, a roztočil plán
                        // mezi dvěma hodnotami.
                        "perf-inc-threshold" => ramp.IncThreshold,
                        "perf-dec-threshold" => adaptive.DecThreshold,
                        "perf-check" => ramp.PerfCheckMs,
                        "perf-dec-time" => ramp.DecTime,
                        _ => item.Value.GetValueOrDefault()
                    };
                    if (TryReadAcSetting(guid, item.Setting, out int current) &&
                        current == desired)
                        continue;

                    if (await MutateAiSettingAsync(guid, item.Setting, desired, ct)
                            .ConfigureAwait(false))
                    {
                        repaired++;
                        LogService.Info("power",
                            $"ADAPTIVE_SELF_HEAL setting={item.Name} value={desired}");
                    }
                }
                return repaired;
            },
            async ct =>
            {
                if (TryActivateSchemeNative(guid)) return;
                var refresh = await PrivilegedProcessRunner.RunAsync(
                    "powercfg.exe", $"/setactive {guid}",
                    TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
                if (!refresh.Success)
                    throw new InvalidOperationException("AI base profile refresh failed");
            },
            token,
            stillActive: () =>
                TryGetActiveSpankyScheme(out string? currentPlan) &&
                string.Equals(currentPlan, guid, StringComparison.OrdinalIgnoreCase))
            .ConfigureAwait(false);
    }
}

