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
    private static bool TryReadPlanAcValueFromRegistry(
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        RegistryKey? schemeKey,
        out int value)
    {
        value = 0;
        if (schemeKey == null) return false;
        string subgroupGuid = ResolvePowerToken(subgroup, aliases);
        string settingGuid = ResolvePowerToken(setting, aliases);
        if (!Guid.TryParse(subgroupGuid, out _) || !Guid.TryParse(settingGuid, out _)) return false;
        try
        {
            using var key = schemeKey.OpenSubKey($@"{subgroupGuid}\{settingGuid}");
            object? raw = key?.GetValue("ACSettingIndex");
            if (raw == null) return false;
            value = Convert.ToInt32(raw);
            return true;
        }
        catch { return false; }
    }

    private static async Task RequirePowerCfgAsync(string args, CancellationToken token)
    {
        var r = await PrivilegedProcessRunner.RunAsync("powercfg.exe", args, TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException((r.StdErr + " " + r.StdOut).Trim());
    }

    private static async Task<IReadOnlyList<(string Subgroup, string Setting, int Expected)>> VerifyPowerValuesBatchAsync(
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

    private static string ResolvePowerToken(string token, IReadOnlyDictionary<string, string> aliases)
    {
        if (Guid.TryParse(token, out Guid parsed)) return parsed.ToString("D");
        if (string.Equals(token, "AWAYMODE", StringComparison.OrdinalIgnoreCase)) return AwayMode;
        return aliases.TryGetValue(token, out string? resolved) ? resolved : token;
    }

    /// Writes one AC value through `PowerWriteACValueIndex`, the API behind
    /// `powercfg /setacvalueindex`. Tokens resolve through the cached alias map,
    /// so an unresolved token, an older native core or a refused write all yield
    /// false and the caller still runs powercfg.
    private static bool TryWritePlanAcValueNative(
        string scheme,
        string subgroup,
        string setting,
        int value,
        IReadOnlyDictionary<string, string> aliases)
    {
        if (value < 0) return false;
        if (!TryResolvePowerGuid(scheme, aliases, out Guid schemeGuid)) return false;
        if (!TryResolvePowerGuid(subgroup, aliases, out Guid subgroupGuid)) return false;
        if (!TryResolvePowerGuid(setting, aliases, out Guid settingGuid)) return false;
        return RustNativeCore.TryWriteAcPowerValueIndex(
            schemeGuid, subgroupGuid, settingGuid, (uint)value, out int code) && code == 0;
    }

    /// Creates the performance plan through `PowerDuplicateScheme`, the API
    /// behind `powercfg /duplicatescheme SCHEME_BALANCED`.
    private static bool TryDuplicateBalancedSchemeNative(
        IReadOnlyDictionary<string, string> aliases,
        out string newGuid)
    {
        newGuid = string.Empty;
        if (!TryResolvePowerGuid("SCHEME_BALANCED", aliases, out Guid source)) return false;
        if (!RustNativeCore.TryDuplicatePowerScheme(source, out Guid created, out int code)) return false;
        if (code != 0 || created == Guid.Empty) return false;
        newGuid = created.ToString("D");
        return true;
    }

    private static bool TryResolvePowerGuid(
        string token,
        IReadOnlyDictionary<string, string> aliases,
        out Guid guid) =>
        Guid.TryParse(ResolvePowerToken(token, aliases), out guid);

    private static async Task<bool> VerifyPowerValueFallbackAsync(
        string guid, string subgroup, string setting, int expectedDecimal, CancellationToken token)
    {
        var r = await ProcessRunner.RunAsync("powercfg.exe", $"/qh {guid} {subgroup} {setting}", TimeSpan.FromSeconds(12), token).ConfigureAwait(false);
        if (!r.Success) throw new InvalidOperationException("Nelze ověřit power setting " + setting + ".");
        // /qh kromě hodnoty tiskne i minimum, maximum a krok, takže podřetec
        // 0x00000000 nebo 0x00000001 sedí vždy a neúspěšný zápis se tváří
        // ověřeně. Na řádku s indexem je jediná AC hodnota, proto se srovnává
        // číslem; výstup bez tohoto řádku je neověřené nastavení, ne shoda.
        Match fallbackValue = AcPowerSettingIndexRegex().Match(r.StdOut);
        return fallbackValue.Success &&
            Convert.ToInt32(fallbackValue.Groups["hex"].Value, 16) == expectedDecimal;
    }

    private static async Task<IReadOnlyDictionary<string, string>> ReadPowerAliasesAsync(CancellationToken token)
    {
        lock (PowerAliasCacheLock)
            if (_powerAliasCache != null) return _powerAliasCache;

        // The alias map decides whether a power read or write can be answered by
        // the native API at all, so the child process was on the path of every
        // plan apply. NativeCore holds the same table; the tool stays for an
        // older core.
        IReadOnlyList<RustNativeCore.PowerAliasRow>? native = RustNativeCore.TryGetPowerAliasRows();
        if (native is { Count: > 0 })
        {
            var nativeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (RustNativeCore.PowerAliasRow row in native)
                nativeMap[row.Symbol] = row.Identifier;
            LogService.Info("performance",
                $"POWER_ALIASES provider=NativeCore aliases={nativeMap.Count}");
            lock (PowerAliasCacheLock)
                return _powerAliasCache ??= nativeMap;
        }

        var map = await ReadPowerAliasesFallbackAsync(token).ConfigureAwait(false);
        LogService.Info("performance", $"POWER_ALIASES provider=powercfg aliases={map.Count}");
        lock (PowerAliasCacheLock)
            return _powerAliasCache ??= map;
    }

    // Fallback for an older installed core: the tool's own text, parsed exactly
    // as before, with its own failure still reported.
    private static async Task<IReadOnlyDictionary<string, string>> ReadPowerAliasesFallbackAsync(CancellationToken token)
    {
        var result = await ProcessRunner.RunAsync("powercfg.exe", "/aliases", TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException("Nelze načíst powercfg aliasy.");

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in (result.StdOut + "\n" + result.StdErr).Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = PowerAliasLineRegex().Match(line);
            if (match.Success) map[match.Groups["alias"].Value] = match.Groups["guid"].Value;
        }
        return map;
    }
}
