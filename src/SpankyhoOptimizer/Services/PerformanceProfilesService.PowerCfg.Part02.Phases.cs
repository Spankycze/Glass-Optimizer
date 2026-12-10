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

    private static async Task<IReadOnlyList<(string Subgroup, string Setting, int Expected)>> VerifyPowerValuesBatchAsyncPhase(
        string guid,
        IReadOnlyList<(string Subgroup, string Setting, int Expected)> items,
        CancellationToken token)
    {
        var aliases = await ReadPowerAliasesAsync(token).ConfigureAwait(false);
        var fallback = new List<(string Subgroup, string Setting, int Expected)>();
        var mismatches = new List<(string Subgroup, string Setting, int Expected)>();
        using RegistryKey? powerSettings = Registry.LocalMachine.OpenSubKey(PowerSettingsRoot);
        using RegistryKey? schemeKey = Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{guid}");
        // Nečitelný výčet nastavení není totéž jako „žádné nastavení zde není".
        // Bez tohoto zastavení by každá položka skončila jako „nepodporovaná“,
        // seznam neshod zůstal prázdný a volající ohlásil ověřeno bez jediné
        // kontroly.
        if (powerSettings == null)
            throw new InvalidOperationException(
                "Nelze otevřít výčet nastavení napájení; read-back hodnot proběhl bez ověření.");

        foreach (var item in items)
        {
            string subgroup = ResolvePowerToken(item.Subgroup, aliases);
            string setting = ResolvePowerToken(item.Setting, aliases);
            if (!IsPowerSettingSupported(subgroup, setting, powerSettings))
                continue;

            if (!Guid.TryParse(subgroup, out _) || !Guid.TryParse(setting, out _) || schemeKey == null)
            {
                fallback.Add(item);
                continue;
            }

            try
            {
                using var key = schemeKey.OpenSubKey($@"{subgroup}\{setting}");
                object? raw = key?.GetValue("ACSettingIndex");
                if (raw == null)
                {
                    fallback.Add(item);
                    continue;
                }

                int actual = Convert.ToInt32(raw);
                if (actual != item.Expected)
                    mismatches.Add(item);
            }
            catch
            {
                fallback.Add(item);
            }
        }

        if (fallback.Count > 0)
        {
            bool[] fallbackResults = await Task.WhenAll(fallback.Select(x =>
                VerifyPowerValueFallbackAsync(guid, x.Subgroup, x.Setting, x.Expected, token))).ConfigureAwait(false);
            for (int i = 0; i < fallback.Count; i++)
            {
                if (!fallbackResults[i])
                    mismatches.Add(fallback[i]);
            }
            LogService.Info("performance", $"POWER_READBACK_FALLBACK count={fallback.Count}");
        }
        return mismatches;
    }
}

