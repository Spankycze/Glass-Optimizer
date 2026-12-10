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

    private static async Task<(string? OriginalGuid, string? NewGuid)> BuildPerformancePreflightAsync(CancellationToken ct, List<string> duplicateGuids)
    {
        string? originalGuid = null;
        string? newGuid = null;
            // One PowerEnumerate pass sees the same complete inventory as the
            // two tool reads and cannot come back truncated or localized in a
            // way that hides the active scheme. An older native core or an
            // ambiguous answer keeps the fail-closed tool preflight.
            PerformanceApplyPreflight? preflightNative = TryBuildPerformanceApplyPreflightNative();
            PerformanceApplyPreflight preflight;
            if (preflightNative != null)
            {
                preflight = preflightNative;
            }
            else
            {
                var active = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct)
                    .ConfigureAwait(false);
                // Read-only preflight MUST establish the real active scheme
                // before creating or mutating a performance power plan.
                if (!active.Success)
                    throw new InvalidOperationException(
                        "Nelze zjistit původní aktivní plán; aplikace profilu byla zablokována.");
                var planList = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/list", TimeSpan.FromSeconds(15), ct)
                    .ConfigureAwait(false);
                preflight = BuildPerformanceApplyPreflight(
                    active.Success, active.StdOut + active.StdErr,
                    planList.Success, planList.StdOut + "\n" + planList.StdErr);
            }
            originalGuid = preflight.ActiveGuid;
            duplicateGuids.AddRange(preflight.ReusableGuids);
            newGuid = duplicateGuids.FirstOrDefault(g => string.Equals(g, originalGuid, StringComparison.OrdinalIgnoreCase)) ?? duplicateGuids.FirstOrDefault();
        return (originalGuid, newGuid);
    }

    private static async Task<(IReadOnlyDictionary<string, string> PowerAliases, string NewGuid, bool CreatedNew)> CreatePerformancePlanAsync(CancellationToken ct, string? newGuid)
    {
        bool createdNew = false;
            // The alias map is needed before the plan is created: it turns
            // SCHEME_BALANCED into the GUID PowerDuplicateScheme expects.
            var powerAliases = await ReadPowerAliasesAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(newGuid))
            {
                if (TryDuplicateBalancedSchemeNative(powerAliases, out string duplicatedGuid))
                {
                    newGuid = duplicatedGuid;
                }
                else
                {
                    var duplicate = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/duplicatescheme SCHEME_BALANCED", TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
                    newGuid = PowerPlanGuidRegex().Match(duplicate.StdOut + duplicate.StdErr).Value;
                    if (!duplicate.Success)
                        throw new InvalidOperationException(
                            "powercfg nepotvrdil vytvoření platného výkonového plánu.");
                }
                if (!Guid.TryParse(newGuid, out Guid createdGuid) ||
                    createdGuid == Guid.Empty)
                    throw new InvalidOperationException(
                        "powercfg nepotvrdil vytvoření platného výkonového plánu.");
                createdNew = true;
                await RequirePowerCfgAsync($"/changename {newGuid} \"Spankyho Performance\"", ct);
            }
        return (powerAliases, newGuid!, createdNew);
    }

    private static async Task ApplyPerformanceSettingsAsync(CancellationToken ct, string newGuid, bool createdNew, List<(string Subgroup, string Setting, int Original)> rollbackValues, IReadOnlyDictionary<string, string> powerAliases, (string Args, string Label, string Target)[] settings, IProgress<PowerProfileProgress>? progress)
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

    private static async Task<(bool GuardCommitted, string Result)> PersistPerformanceProfileAsync(AdaptivePowerProfile adaptive, CancellationToken ct, string vendor, string cpu, bool mobile, int epp, string newGuid, bool createdNew, List<string> duplicateGuids, IProgress<PowerProfileProgress>? progress)
    {
        const int totalSteps = 45;
        int progressStep = 0;
        bool guardCommitted = false;
        void Report(string stage, string detail, int? percent = null)
        {
            int pct = percent ?? Math.Clamp((int)Math.Round(progressStep * 100d / totalSteps), 0, 100);
            progress?.Report(new PowerProfileProgress(progressStep, totalSteps, pct, stage, detail));
        }
            progressStep = 44;
            Report("Persistence", "Ověřuji Power Plan guard před úklidem duplicit…", 98);
            await EnsureGuardThenCleanupPerformanceDuplicatesAsync(
                newGuid, duplicateGuids,
                (guid, t) => PowerPlanGuardService.EnsureAsync(guid, t),
                async t =>
                {
                    // Fallback for a core without the scheme read: the tool's
                    // own answer, verified by the same managed checks.
                    var current = await ProcessRunner.RunAsync(
                        "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), t)
                        .ConfigureAwait(false);
                    return (current.Success, current.StdOut + current.StdErr);
                },
                (plan, duplicate) =>
                    TryEnsureDuplicatePowerPlanDeletionStillSafeNative(plan, duplicate),
                async (guid, t) =>
                {
                    // PowerDeleteScheme is the API behind `powercfg /delete`;
                    // the active scheme and an older native core stay on the
                    // privileged process path, which reports the same success.
                    if (Guid.TryParse(guid, out Guid duplicate) &&
                        RustNativeCore.TryDeletePowerScheme(duplicate, out int deleteCode) &&
                        deleteCode == 0)
                    {
                        LogService.Info("power", $"Removed duplicate Spankyho Performance guid={guid}");
                        return true;
                    }

                    var del = await PrivilegedProcessRunner.RunAsync(
                        "powercfg.exe", $"/delete {guid}", TimeSpan.FromSeconds(12), t)
                        .ConfigureAwait(false);
                    if (del.Success)
                        LogService.Info("power", $"Removed duplicate Spankyho Performance guid={guid}");
                    else
                        LogService.Error("power", $"Duplicate cleanup failed guid={guid}: {del.StdErr}{del.StdOut}");
                    return del.Success;
                },
                failure => LogService.Error("power", failure),
                () => guardCommitted = true, ct).ConfigureAwait(false);
            PowerPlanStateService.InvalidateCache();
            progressStep = 45; Report("Hotovo", "Power plán byl aplikován. Probíhá finální UI read-back…", 100);
            LogService.Info("power", $"Performance profile verified guid={newGuid} reused={!createdNew} cpu={cpu} vendor={vendor} arch={adaptive.Architecture} logical={adaptive.LogicalProcessors} epp={epp}");
            string result = $"CPU: {cpu}\nPlatforma: {(mobile ? "Notebook" : "Desktop")}\nHW profil: {adaptive.Architecture} • {adaptive.LogicalProcessors} logical CPU\nAdaptive CPU V3: {vendor}\nCPU minimum/max: 5 / 100 %\nEPP: {epp}\nBoost: Efficient Aggressive\nCPPC autonomous: Enabled\nPerformance increase/decrease: Rocket / Single\nThresholds: {adaptive.IncThreshold}% / {adaptive.DecThreshold}%\nCore parking min/max: {adaptive.CoreMin}% / 100%\nLatency hint: 100% unpark, EPP 0, perf 100\nDuty cycling: Disabled\nCPU idle states: Enabled\nWake timers: Important only\nHybrid sleep: Off\nAway mode: Off\nVideo playback: Performance / Quality\nDisplay/Disk/Sleep/Hibernate timeout: Never na AC\nNVMe APST/NOPPME: Off na AC\nUSB suspend: {(mobile ? "Windows/úsporný" : "Off na AC")}\nWi-Fi: Maximum Performance na AC\nPower plan byl aktivován a ověřen read-backem.\nPersistence: Power Plan guard ho 30 s po přihlášení znovu aktivuje.";
        return (guardCommitted, result);
    }
}

