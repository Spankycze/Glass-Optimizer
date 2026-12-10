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
    private static bool TryParseSetAcValueArgs(string args, out string subgroup, out string setting, out int value)
    {
        subgroup = string.Empty;
        setting = string.Empty;
        value = 0;
        // The native rule splits the same argument into the same three fields and
        // leaves the number to this side, so a value the parser rejects is no
        // argument on both paths; it only abstains on a text the two engines
        // could read differently.
        if (RustNativeCore.TryReadSetAcValueFields(
                args, out string nativeGroup, out string nativeSetting, out string nativeValue))
        {
            if (nativeValue.Length == 0 || !int.TryParse(nativeValue, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value)) return false;
            subgroup = nativeGroup;
            setting = nativeSetting;
            return true;
        }
        var match = SetAcValueIndexArgsRegex().Match(args ?? string.Empty);
        if (!match.Success || !int.TryParse(match.Groups["val"].Value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value)) return false;
        subgroup = match.Groups["group"].Value;
        setting = match.Groups["setting"].Value;
        return true;
    }

    private static bool IsPowerSettingSupported(
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        RegistryKey? powerSettings)
    {
        return IsPowerSettingSupported(
            ResolvePowerToken(subgroup, aliases), ResolvePowerToken(setting, aliases), powerSettings);
    }

    private static bool IsPowerSettingSupported(
        string subgroupGuid, string settingGuid, RegistryKey? powerSettings)
    {
        if (!Guid.TryParse(subgroupGuid, out _) || !Guid.TryParse(settingGuid, out _)) return true;
        // A PowerSettings parent that cannot be opened cannot yield any leaf either,
        // which is what the full HKLM walk used to report key by key.
        if (powerSettings == null) return false;
        try
        {
            using var key = powerSettings.OpenSubKey($@"{subgroupGuid}\{settingGuid}");
            return key != null;
        }
        catch { return true; }
    }


    private static async Task RestorePerformancePowerValuesAsync(
        string guid,
        IReadOnlyList<(string Subgroup, string Setting, int Original)> values)
    {
        if (!Guid.TryParse(guid, out Guid scheme))
            throw new InvalidOperationException("Rollback power values nemá platné GUID schématu.");
        using RegistryKey? schemeKey = Registry.LocalMachine.OpenSubKey($@"{PowerSchemesRoot}\{guid}");
        int failures = 0;

        foreach (var item in values.Reverse())
        {
            try
            {
                bool restored = false;
                if (item.Original >= 0 &&
                    Guid.TryParse(item.Subgroup, out Guid subgroup) &&
                    Guid.TryParse(item.Setting, out Guid setting) &&
                    RustNativeCore.TryWriteAcPowerValueIndex(
                        scheme, subgroup, setting, (uint)item.Original, out int writeCode) &&
                    writeCode == 0 &&
                    RustNativeCore.TryReadAcPowerValueIndex(
                        scheme, subgroup, setting, out uint nativeRead) &&
                    nativeRead == (uint)item.Original)
                    restored = true;

                if (!restored)
                    await RequirePowerCfgAsync(
                        $"/setacvalueindex {guid} {item.Subgroup} {item.Setting} {item.Original}",
                        CancellationToken.None).ConfigureAwait(false);

                bool confirmed = false;
                if (Guid.TryParse(item.Subgroup, out Guid confirmSubgroup) &&
                    Guid.TryParse(item.Setting, out Guid confirmSetting) &&
                    RustNativeCore.TryReadAcPowerValueIndex(
                        scheme, confirmSubgroup, confirmSetting, out uint confirmedNative) &&
                    confirmedNative == (uint)item.Original)
                    confirmed = true;

                if (!confirmed && schemeKey != null)
                {
                    using var key = schemeKey.OpenSubKey($@"{item.Subgroup}\{item.Setting}");
                    object? raw = key?.GetValue("ACSettingIndex");
                    confirmed = raw != null && Convert.ToInt32(raw) == item.Original;
                }

                if (!confirmed)
                {
                    failures++;
                    LogService.Error("power",
                        $"Rollback power value neprošel read-back {item.Setting} original={item.Original}.");
                }
            }
            catch (Exception ex)
            {
                failures++;
                LogService.Error("power", $"Rollback power value selhal {item.Setting}", ex);
            }
        }

        if (failures > 0)
            throw new InvalidOperationException(
                $"Rollback power values nepotvrdil {failures} z {values.Count} hodnot.");
    }


    private static readonly object PowerAliasCacheLock = new();
    private static IReadOnlyDictionary<string, string>? _powerAliasCache;


    // Pure preflight for destructive duplicate-plan cleanup. A failed or
    // unparsable /getactivescheme previously left activeGuid empty, selected
    // the first candidate and could DELETE the genuinely active scheme.
    // A failed /list could likewise be mistaken for a complete inventory.
    internal sealed record DuplicatePowerPlanCleanupPlan(
        string ActiveGuid, string? KeepGuid, string[] DeleteGuids);
}
