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
    public static Task<string> ApplyPerformancePowerProfileAsync(CancellationToken token = default)
        => ApplyPerformancePowerProfileAsync(null, token);

    public static async Task<string> ApplyPerformancePowerProfileAsync(IProgress<PowerProfileProgress>? progress, CancellationToken token = default)
    {
        return await OperationCoordinator.RunExclusiveAsync("performance-power", async ct =>
        {
            var adaptive = GetAdaptivePowerProfile();
            const int totalSteps = 45;
            int progressStep = 0;
            void Report(string stage, string detail, int? percent = null)
            {
                int pct = percent ?? Math.Clamp((int)Math.Round(progressStep * 100d / totalSteps), 0, 100);
                progress?.Report(new PowerProfileProgress(progressStep, totalSteps, pct, stage, detail));
            }
            Report("Příprava", "Načítám aktivní power plán…", 1);
            string vendor = adaptive.Vendor;
            string cpu = adaptive.CpuName;
            bool mobile = adaptive.Mobile;
            int epp = adaptive.Epp;
            int boost = adaptive.Boost;
            string? originalGuid = null;
            string? newGuid = null;
            bool createdNew = false;
            bool guardCommitted = false;
            var duplicateGuids = new List<string>();
            var rollbackValues = new List<(string Subgroup, string Setting, int Original)>();
            try
            {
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
                var settings = new (string Args, string Label, string Target)[]
                {
                    ($"/setacvalueindex {newGuid} SUB_PROCESSOR PROCTHROTTLEMIN 5", "CPU minimum", "5 %"),
                    ($"/setacvalueindex {newGuid} SUB_PROCESSOR PROCTHROTTLEMAX 100", "CPU maximum", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {BoostMode} {boost}", "Boost mode", "Efficient Aggressive"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {Epp} {epp}", "Energy Performance Preference", $"EPP {epp}"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {Cooling} 1", "System cooling policy", "Active"),
                    ($"/setacvalueindex {newGuid} SUB_PCIEXPRESS ASPM 0", "PCI Express ASPM", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK DISKIDLE 0", "Disk idle timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmePrimaryIdleTimeout} 0", "Primary NVMe Idle Timeout", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeSecondaryIdleTimeout} 0", "Secondary NVMe Idle Timeout", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmePrimaryLatencyTolerance} 0", "Primary NVMe APST latency", "0 ms"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeSecondaryLatencyTolerance} 0", "Secondary NVMe APST latency", "0 ms"),
                    ($"/setacvalueindex {newGuid} SUB_DISK {NvmeNoppme} 0", "NVMe NOPPME", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_VIDEO VIDEOIDLE 0", "Display idle timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP STANDBYIDLE 0", "Sleep timeout", "Never"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP HIBERNATEIDLE 0", "Hibernate timeout", "Never"),
                    ($"/setacvalueindex {newGuid} 2a737441-1930-4402-8d77-b2bebba308a3 0853a681-27c8-4100-a2fd-82013e970683 {(mobile ? 1 : 0)}", "USB selective suspend", mobile ? "Windows default" : "Off"),
                    ($"/setacvalueindex {newGuid} 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0", "Wi-Fi power saving", "Maximum Performance"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfAutonomous} 1", "CPPC autonomous mode", "Enabled"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfIncPolicy} {adaptive.IncPolicy}", "Performance increase policy", "Rocket"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDecPolicy} {adaptive.DecPolicy}", "Performance decrease policy", "Single"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfIncThreshold} {adaptive.IncThreshold}", "Increase threshold", $"{adaptive.IncThreshold} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDecThreshold} {adaptive.DecThreshold}", "Decrease threshold", $"{adaptive.DecThreshold} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfCheck} {adaptive.PerfCheckMs}", "Performance check interval", $"{adaptive.PerfCheckMs} ms"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkMin} {adaptive.CoreMin}", "Core Parking minimum", $"{adaptive.CoreMin} %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkMax} 100", "Core Parking maximum", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkIncPolicy} 2", "Core Parking increase policy", "Fast"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkDecPolicy} 0", "Core Parking decrease policy", "Ideal"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkIncTime} 1", "Core Parking increase time", "1 interval"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {CoreParkDecTime} 10", "Core Parking decrease time", "10 intervals"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintUnpark} 100", "Latency hint unpark", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintEpp} 10", "Latency hint EPP", "10"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {LatencyHintPerf} 100", "Latency hint performance", "100 %"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {PerfDutyCycling} 0", "Processor duty cycling", "Disabled"),
                    ($"/setacvalueindex {newGuid} {CpuSubgroup} {IdleDisable} 0", "CPU idle states", "Enabled"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP RTCWAKE 2", "Wake timers", "Important only"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP HYBRIDSLEEP 0", "Hybrid Sleep", "Off"),
                    ($"/setacvalueindex {newGuid} SUB_SLEEP AWAYMODE 0", "Away Mode", "Off"),
                    ($"/setacvalueindex {newGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 10778347-1370-4ee0-8bbd-33bdacaade49 1", "Video playback bias", "Performance"),
                    ($"/setacvalueindex {newGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 0", "Video quality bias", "Optimize Quality")
                };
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
                progressStep = 42; Report("Aktivace", "Aktivuji Spankyho Performance…", 76);
                if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(newGuid)))
                    await RequirePowerCfgAsync($"/setactive {newGuid}", ct);
                // The activation is PowerSetActiveScheme, so the confirmation is the
                // matching PowerGetActiveScheme. A genuine mismatch still throws; only
                // a core that cannot answer falls back to the tool read.
                if (!await WaitForAppliedPowerSchemeReadbackNativeAsync(newGuid, ct).ConfigureAwait(false))
                {
                    var verifyActive = await ProcessRunner.RunAsync("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    EnsureAppliedPowerSchemeReadback(
                        newGuid, verifyActive.Success, verifyActive.StdOut + verifyActive.StdErr);
                }
                progressStep = 43; Report("Ověření", "Aktivní plán potvrzen. Paralelně ověřuji CPU, sleep a latency hodnoty…", 82);
                var verifyItems = new (string Subgroup, string Setting, int Expected)[]
                {
                    ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 5),
                    ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100),
                    (CpuSubgroup, BoostMode, boost),
                    (CpuSubgroup, Epp, epp),
                    (CpuSubgroup, Cooling, 1),
                    ("SUB_PCIEXPRESS", "ASPM", 0),
                    ("SUB_DISK", "DISKIDLE", 0),
                    ("SUB_DISK", NvmePrimaryIdleTimeout, 0),
                    ("SUB_DISK", NvmeSecondaryIdleTimeout, 0),
                    ("SUB_DISK", NvmePrimaryLatencyTolerance, 0),
                    ("SUB_DISK", NvmeSecondaryLatencyTolerance, 0),
                    ("SUB_DISK", NvmeNoppme, 0),
                    ("SUB_VIDEO", "VIDEOIDLE", 0),
                    ("SUB_SLEEP", "STANDBYIDLE", 0),
                    ("SUB_SLEEP", "HIBERNATEIDLE", 0),
                    ("2a737441-1930-4402-8d77-b2bebba308a3", "0853a681-27c8-4100-a2fd-82013e970683", mobile ? 1 : 0),
                    ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0),
                    (CpuSubgroup, PerfAutonomous, 1),
                    (CpuSubgroup, PerfIncPolicy, adaptive.IncPolicy),
                    (CpuSubgroup, PerfDecPolicy, adaptive.DecPolicy),
                    (CpuSubgroup, PerfIncThreshold, adaptive.IncThreshold),
                    (CpuSubgroup, PerfDecThreshold, adaptive.DecThreshold),
                    (CpuSubgroup, PerfCheck, adaptive.PerfCheckMs),
                    (CpuSubgroup, CoreParkMin, adaptive.CoreMin),
                    (CpuSubgroup, CoreParkMax, 100),
                    (CpuSubgroup, CoreParkIncPolicy, 2),
                    (CpuSubgroup, CoreParkDecPolicy, 0),
                    (CpuSubgroup, CoreParkIncTime, 1),
                    (CpuSubgroup, CoreParkDecTime, 10),
                    (CpuSubgroup, LatencyHintUnpark, 100),
                    (CpuSubgroup, LatencyHintEpp, 10),
                    (CpuSubgroup, LatencyHintPerf, 100),
                    (CpuSubgroup, PerfDutyCycling, 0),
                    (CpuSubgroup, IdleDisable, 0),
                    ("SUB_SLEEP", "RTCWAKE", 2),
                    ("SUB_SLEEP", "HYBRIDSLEEP", 0),
                    ("SUB_SLEEP", "AWAYMODE", 0),
                    ("9596fb26-9850-41fd-ac3e-f7c3c00afd4b", "10778347-1370-4ee0-8bbd-33bdacaade49", 1),
                    ("9596fb26-9850-41fd-ac3e-f7c3c00afd4b", "34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4", 0)
                };
                var verifyPerf = System.Diagnostics.Stopwatch.StartNew();
                var readBackMismatches = await VerifyPowerValuesBatchAsync(newGuid, verifyItems, ct);
                if (readBackMismatches.Count > 0)
                {
                    LogService.Info("performance", $"POWER_READBACK_RETRY count={readBackMismatches.Count}");
                    int retryNative = 0;
                    foreach (var item in readBackMismatches)
                    {
                        // The first pass already writes natively, so the retry has no
                        // reason to launch a process per setting when the core answers.
                        if (TryWritePlanAcValueNative(
                                newGuid, item.Subgroup, item.Setting, item.Expected, powerAliases))
                        {
                            retryNative++;
                            continue;
                        }
                        await RequirePowerCfgAsync(
                            $"/setacvalueindex {newGuid} {item.Subgroup} {item.Setting} {item.Expected}", ct);
                    }
                    LogService.Info("performance", $"POWER_READBACK_RETRY_NATIVE writes={retryNative} of={readBackMismatches.Count}");
                    if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(newGuid)))
                        await RequirePowerCfgAsync($"/setactive {newGuid}", ct);
                    var remainingMismatches = await VerifyPowerValuesBatchAsync(newGuid, verifyItems, ct);
                    if (remainingMismatches.Count > 0)
                    {
                        var item = remainingMismatches[0];
                        throw new InvalidOperationException(
                            $"Read-back {item.Setting} nepotvrdil hodnotu {item.Expected} ani po opakování zápisu.");
                    }
                }
                LogService.Info("performance", $"POWER_READBACK_BATCH count={verifyItems.Length} ms={verifyPerf.ElapsedMilliseconds}");
                progressStep = 44; Report("Ověření", "Read-back hlavních Adaptive CPU V3 hodnot je v pořádku.", 96);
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
                return $"CPU: {cpu}\nPlatforma: {(mobile ? "Notebook" : "Desktop")}\nHW profil: {adaptive.Architecture} • {adaptive.LogicalProcessors} logical CPU\nAdaptive CPU V3: {vendor}\nCPU minimum/max: 5 / 100 %\nEPP: {epp}\nBoost: Efficient Aggressive\nCPPC autonomous: Enabled\nPerformance increase/decrease: Rocket / Single\nThresholds: {adaptive.IncThreshold}% / {adaptive.DecThreshold}%\nCore parking min/max: {adaptive.CoreMin}% / 100%\nLatency hint: 100% unpark, EPP 0, perf 100\nDuty cycling: Disabled\nCPU idle states: Enabled\nWake timers: Important only\nHybrid sleep: Off\nAway mode: Off\nVideo playback: Performance / Quality\nDisplay/Disk/Sleep/Hibernate timeout: Never na AC\nNVMe APST/NOPPME: Off na AC\nUSB suspend: {(mobile ? "Windows/úsporný" : "Off na AC")}\nWi-Fi: Maximum Performance na AC\nPower plan byl aktivován a ověřen read-backem.\nPersistence: Power Plan guard ho 30 s po přihlášení znovu aktivuje.";
            }
            catch
            {
                // Once persistence has been committed, rolling back the
                // active scheme or removing its target would make the
                // configured guard inconsistent with the profile.
                if (guardCommitted)
                {
                    LogService.Error("power",
                        "Performance guard committed; rollback skipped after later failure.");
                    throw;
                }
                if (!createdNew && !string.IsNullOrWhiteSpace(newGuid) && rollbackValues.Count > 0)
                {
                    try
                    {
                        await RestorePerformancePowerValuesAsync(newGuid, rollbackValues)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("power", "Rollback power values threw", ex);
                    }
                }
                if (!string.IsNullOrWhiteSpace(originalGuid))
                {
                    try
                    {
                        bool restored = Guid.TryParse(originalGuid, out Guid previous)
                            ? RustNativeCore.TrySetActivePowerScheme(previous)
                            : false;
                        if (!restored)
                        {
                            var rollback = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/setactive {originalGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                            if (!rollback.Success) LogService.Error("power", "Rollback active scheme failed: " + rollback.StdErr + rollback.StdOut);
                        }
                        if (!Guid.TryParse(originalGuid, out Guid expected))
                            LogService.Error("power", "Rollback active scheme má neplatné GUID.");
                        else if (!RustNativeCore.TryGetActivePowerScheme(out Guid actual))
                            LogService.Error("power", "Rollback active scheme read-back není dostupný.");
                        else if (actual != expected)
                            LogService.Error("power",
                                $"Rollback active scheme neprošel read-back expected={expected:D} actual={actual:D}.");
                    }
                    catch (Exception ex) { LogService.Error("power", "Rollback active scheme threw", ex); }
                }
                if (createdNew && !string.IsNullOrWhiteSpace(newGuid))
                {
                    try
                    {
                        bool removed = Guid.TryParse(newGuid, out Guid created)
                            && RustNativeCore.TryDeletePowerScheme(created, out int deleteCode) && deleteCode == 0;
                        if (!removed)
                        {
                            var cleanup = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/delete {newGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                            if (!cleanup.Success) LogService.Error("power", "Rollback cleanup failed: " + cleanup.StdErr + cleanup.StdOut);
                        }
                    }
                    catch (Exception ex) { LogService.Error("power", "Rollback cleanup threw", ex); }
                }
                throw;
            }
            finally
            {
                // The rollback path switches the active scheme back and deletes
                // the created plan, then throws without ever reaching the
                // success invalidation; every exit must stop vouching for
                // cached power readings.
                PowerPlanStateService.InvalidateCache();
            }
        }, TimeSpan.FromSeconds(90), token);
    }
}
