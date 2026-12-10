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

    private static async Task ApplyPerformanceSettingsPhaseAsync(CancellationToken ct, string newGuid, bool createdNew, List<(string Subgroup, string Setting, int Original)> rollbackValues, IReadOnlyDictionary<string, string> powerAliases, (string Args, string Label, string Target)[] settings, IProgress<PowerProfileProgress>? progress)
    {
        const int totalSteps = 45;
        int progressStep = 0;
        void Report(string stage, string detail, int? percent = null)
        {
            int pct = percent ?? Math.Clamp((int)Math.Round(progressStep * 100d / totalSteps), 0, 100);
            progress?.Report(new PowerProfileProgress(progressStep, totalSteps, pct, stage, detail));
        }
            int changedSettings = 0;
            int nativeWrites = 0;
            int unchangedSettings = 0;
            int unsupportedSettings = 0;
            // Every setting of this pass probes the same two key paths, so each is
            // walked from HKLM once and the leaves open relatively from the handle.
            using RegistryKey? powerSettings =
                Registry.LocalMachine.OpenSubKey(PowerSettingsRoot);
            using RegistryKey? appliedScheme =
                Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{newGuid}");
            for (int i = 0; i < settings.Length; i++)
            {
                var item = settings[i];
                progressStep = 3 + i;
                int pct = 6 + (int)Math.Round((i + 1) * 68d / settings.Length);

                bool writtenNatively = false;
                if (TryParseSetAcValueArgs(item.Args, out string subgroup, out string setting, out int desired))
                {
                    if (!IsPowerSettingSupported(subgroup, setting, powerAliases, powerSettings))
                    {
                        unsupportedSettings++;
                        Report("Přeskočeno", $"{item.Label} není na tomto systému podporováno", pct);
                        continue;
                    }

                    int? originalValue = null;
                    if (TryReadPlanAcValueFromRegistry(subgroup, setting, powerAliases, appliedScheme, out int current))
                    {
                        originalValue = current;
                        if (current == desired)
                        {
                            unchangedSettings++;
                            Report("Kontrola", $"{item.Label} už odpovídá", pct);
                            continue;
                        }
                    }

                    if (!createdNew)
                    {
                        if (originalValue is null)
                        {
                            if (!Guid.TryParse(newGuid, out Guid schemeGuid) ||
                                !TryReadPlanAcValueNative(schemeGuid, subgroup, setting, powerAliases, out int nativeCurrent))
                                throw new InvalidOperationException(
                                    $"Nelze získat původní hodnotu {item.Label}; zápis byl zablokován.");
                            originalValue = nativeCurrent;
                        }

                        string rollbackSubgroup = ResolvePowerToken(subgroup, powerAliases);
                        string rollbackSetting = ResolvePowerToken(setting, powerAliases);
                        if (!Guid.TryParse(rollbackSubgroup, out _) ||
                            !Guid.TryParse(rollbackSetting, out _))
                            throw new InvalidOperationException(
                                $"Nelze jednoznačně určit původní nastavení {item.Label}; zápis byl zablokován.");
                        rollbackValues.Add((rollbackSubgroup, rollbackSetting, originalValue.Value));
                    }

                    writtenNatively = TryWritePlanAcValueNative(
                        newGuid, subgroup, setting, desired, powerAliases);
                }

                Report("Aplikuji", $"{item.Label} → {item.Target}", pct);
                if (writtenNatively) nativeWrites++;
                else await RequirePowerCfgAsync(item.Args, ct);
                changedSettings++;
            }
            LogService.Info("performance", $"POWER_SELECTIVE_APPLY changed={changedSettings} unchanged={unchangedSettings} unsupported={unsupportedSettings} native={nativeWrites} total={settings.Length}");
    }
}

