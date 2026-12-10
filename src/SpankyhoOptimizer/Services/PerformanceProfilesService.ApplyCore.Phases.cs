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

    private sealed class ApplyCoreState
    {
        internal IProgress<PowerProfileProgress>? Progress { get; init; }
        internal int ProgressStep { get; set; }
        internal AdaptivePowerProfile Adaptive { get; set; } = null!;
        internal string Vendor { get; set; } = string.Empty;
        internal string Cpu { get; set; } = string.Empty;
        internal bool Mobile { get; set; }
        internal int Epp { get; set; }
        internal int Boost { get; set; }
        internal string? OriginalGuid { get; set; }
        internal string? NewGuid { get; set; }
        internal bool CreatedNew { get; set; }
        internal bool GuardCommitted { get; set; }
        internal List<string> DuplicateGuids { get; set; } = new();
        internal List<(string Subgroup, string Setting, int Original)> RollbackValues { get; set; } = new();
    }

    private static ApplyCoreState CreateApplyCoreState(IProgress<PowerProfileProgress>? progress)
    {
        var state = new ApplyCoreState { Progress = progress };
        state.Adaptive = GetAdaptivePowerProfile();
        state.ProgressStep = 0;
        ApplyCoreReport(state, "Příprava", "Načítám aktivní power plán…", 1);
        state.Vendor = state.Adaptive.Vendor;
        state.Cpu = state.Adaptive.CpuName;
        state.Mobile = state.Adaptive.Mobile;
        state.Epp = state.Adaptive.Epp;
        state.Boost = state.Adaptive.Boost;
        state.OriginalGuid = null;
        state.NewGuid = null;
        state.CreatedNew = false;
        state.GuardCommitted = false;
        state.DuplicateGuids = new List<string>();
        state.RollbackValues = new List<(string Subgroup, string Setting, int Original)>();
        return state;
    }

    private static void ApplyCoreReport(ApplyCoreState state, string stage, string detail, int? percent = null)
    {
        const int totalSteps = 45;
        int pct = percent ?? Math.Clamp((int)Math.Round(state.ProgressStep * 100d / totalSteps), 0, 100);
        state.Progress?.Report(new PowerProfileProgress(state.ProgressStep, totalSteps, pct, stage, detail));
    }

    private static async Task<string> ApplyPerformanceCoreBodyAsync(ApplyCoreState state, CancellationToken ct)
    {
            (state.OriginalGuid, state.NewGuid) = await BuildPerformancePreflightAsync(ct, state.DuplicateGuids);

            (var powerAliases, state.NewGuid, state.CreatedNew) = await CreatePerformancePlanAsync(ct, state.NewGuid).ConfigureAwait(false);

            var settings = new (string Args, string Label, string Target)[]
            {
                ($"/setacvalueindex {state.NewGuid} SUB_PROCESSOR PROCTHROTTLEMIN 5", "CPU minimum", "5 %"),
                ($"/setacvalueindex {state.NewGuid} SUB_PROCESSOR PROCTHROTTLEMAX 100", "CPU maximum", "100 %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {BoostMode} {state.Boost}", "Boost mode", "Efficient Aggressive"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {Epp} {state.Epp}", "Energy Performance Preference", $"EPP {state.Epp}"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {Cooling} 1", "System cooling policy", "Active"),
                ($"/setacvalueindex {state.NewGuid} SUB_PCIEXPRESS ASPM 0", "PCI Express ASPM", "Off"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK DISKIDLE 0", "Disk idle timeout", "Never"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK {NvmePrimaryIdleTimeout} 0", "Primary NVMe Idle Timeout", "Off"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK {NvmeSecondaryIdleTimeout} 0", "Secondary NVMe Idle Timeout", "Off"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK {NvmePrimaryLatencyTolerance} 0", "Primary NVMe APST latency", "0 ms"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK {NvmeSecondaryLatencyTolerance} 0", "Secondary NVMe APST latency", "0 ms"),
                ($"/setacvalueindex {state.NewGuid} SUB_DISK {NvmeNoppme} 0", "NVMe NOPPME", "Off"),
                ($"/setacvalueindex {state.NewGuid} SUB_VIDEO VIDEOIDLE 0", "Display idle timeout", "Never"),
                ($"/setacvalueindex {state.NewGuid} SUB_SLEEP STANDBYIDLE 0", "Sleep timeout", "Never"),
                ($"/setacvalueindex {state.NewGuid} SUB_SLEEP HIBERNATEIDLE 0", "Hibernate timeout", "Never"),
                ($"/setacvalueindex {state.NewGuid} 2a737441-1930-4402-8d77-b2bebba308a3 0853a681-27c8-4100-a2fd-82013e970683 {(state.Mobile ? 1 : 0)}", "USB selective suspend", state.Mobile ? "Windows default" : "Off"),
                ($"/setacvalueindex {state.NewGuid} 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 0", "Wi-Fi power saving", "Maximum Performance"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfAutonomous} 1", "CPPC autonomous mode", "Enabled"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfIncPolicy} {state.Adaptive.IncPolicy}", "Performance increase policy", "Rocket"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfDecPolicy} {state.Adaptive.DecPolicy}", "Performance decrease policy", "Single"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfIncThreshold} {state.Adaptive.IncThreshold}", "Increase threshold", $"{state.Adaptive.IncThreshold} %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfDecThreshold} {state.Adaptive.DecThreshold}", "Decrease threshold", $"{state.Adaptive.DecThreshold} %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfCheck} {state.Adaptive.PerfCheckMs}", "Performance check interval", $"{state.Adaptive.PerfCheckMs} ms"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkMin} {state.Adaptive.CoreMin}", "Core Parking minimum", $"{state.Adaptive.CoreMin} %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkMax} 100", "Core Parking maximum", "100 %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkIncPolicy} 2", "Core Parking increase policy", "Fast"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkDecPolicy} 0", "Core Parking decrease policy", "Ideal"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkIncTime} 1", "Core Parking increase time", "1 interval"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {CoreParkDecTime} 10", "Core Parking decrease time", "10 intervals"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {LatencyHintUnpark} 100", "Latency hint unpark", "100 %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {LatencyHintEpp} 10", "Latency hint EPP", "10"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {LatencyHintPerf} 100", "Latency hint performance", "100 %"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {PerfDutyCycling} 0", "Processor duty cycling", "Disabled"),
                ($"/setacvalueindex {state.NewGuid} {CpuSubgroup} {IdleDisable} 0", "CPU idle states", "Enabled"),
                ($"/setacvalueindex {state.NewGuid} SUB_SLEEP RTCWAKE 2", "Wake timers", "Important only"),
                ($"/setacvalueindex {state.NewGuid} SUB_SLEEP HYBRIDSLEEP 0", "Hybrid Sleep", "Off"),
                ($"/setacvalueindex {state.NewGuid} SUB_SLEEP AWAYMODE 0", "Away Mode", "Off"),
                ($"/setacvalueindex {state.NewGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 10778347-1370-4ee0-8bbd-33bdacaade49 1", "Video playback bias", "Performance"),
                ($"/setacvalueindex {state.NewGuid} 9596fb26-9850-41fd-ac3e-f7c3c00afd4b 34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4 0", "Video quality bias", "Optimize Quality")
            };

            await ApplyPerformanceSettingsAsync(ct, state.NewGuid, state.CreatedNew, state.RollbackValues, powerAliases, settings, state.Progress).ConfigureAwait(false);

            state.ProgressStep = 42; ApplyCoreReport(state, "Aktivace", "Aktivuji Spankyho Performance…", 76);
            if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(state.NewGuid)))
                await RequirePowerCfgAsync($"/setactive {state.NewGuid}", ct);
            // The activation is PowerSetActiveScheme, so the confirmation is the
            // matching PowerGetActiveScheme. A genuine mismatch still throws; only
            // a core that cannot answer falls back to the tool read.
            if (!await WaitForAppliedPowerSchemeReadbackNativeAsync(state.NewGuid, ct).ConfigureAwait(false))
            {
                var verifyActive = await ProcessRunner.RunAsync("powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                EnsureAppliedPowerSchemeReadback(
                    state.NewGuid, verifyActive.Success, verifyActive.StdOut + verifyActive.StdErr);
            }
            state.ProgressStep = 43; ApplyCoreReport(state, "Ověření", "Aktivní plán potvrzen. Paralelně ověřuji CPU, sleep a latency hodnoty…", 82);
            var verifyItems = new (string Subgroup, string Setting, int Expected)[]
            {
                ("SUB_PROCESSOR", "PROCTHROTTLEMIN", 5),
                ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100),
                (CpuSubgroup, BoostMode, state.Boost),
                (CpuSubgroup, Epp, state.Epp),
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
                ("2a737441-1930-4402-8d77-b2bebba308a3", "0853a681-27c8-4100-a2fd-82013e970683", state.Mobile ? 1 : 0),
                ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0),
                (CpuSubgroup, PerfAutonomous, 1),
                (CpuSubgroup, PerfIncPolicy, state.Adaptive.IncPolicy),
                (CpuSubgroup, PerfDecPolicy, state.Adaptive.DecPolicy),
                (CpuSubgroup, PerfIncThreshold, state.Adaptive.IncThreshold),
                (CpuSubgroup, PerfDecThreshold, state.Adaptive.DecThreshold),
                (CpuSubgroup, PerfCheck, state.Adaptive.PerfCheckMs),
                (CpuSubgroup, CoreParkMin, state.Adaptive.CoreMin),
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
            var readBackMismatches = await VerifyPowerValuesBatchAsync(state.NewGuid, verifyItems, ct);
            if (readBackMismatches.Count > 0)
            {
                LogService.Info("performance", $"POWER_READBACK_RETRY count={readBackMismatches.Count}");
                int retryNative = 0;
                foreach (var item in readBackMismatches)
                {
                    // The first pass already writes natively, so the retry has no
                    // reason to launch a process per setting when the core answers.
                    if (TryWritePlanAcValueNative(
                            state.NewGuid, item.Subgroup, item.Setting, item.Expected, powerAliases))
                    {
                        retryNative++;
                        continue;
                    }
                    await RequirePowerCfgAsync(
                        $"/setacvalueindex {state.NewGuid} {item.Subgroup} {item.Setting} {item.Expected}", ct);
                }
                LogService.Info("performance", $"POWER_READBACK_RETRY_NATIVE writes={retryNative} of={readBackMismatches.Count}");
                if (!RustNativeCore.TrySetActivePowerScheme(Guid.Parse(state.NewGuid)))
                    await RequirePowerCfgAsync($"/setactive {state.NewGuid}", ct);
                var remainingMismatches = await VerifyPowerValuesBatchAsync(state.NewGuid, verifyItems, ct);
                if (remainingMismatches.Count > 0)
                {
                    var item = remainingMismatches[0];
                    throw new InvalidOperationException(
                        $"Read-back {item.Setting} nepotvrdil hodnotu {item.Expected} ani po opakování zápisu.");
                }
            }
            LogService.Info("performance", $"POWER_READBACK_BATCH count={verifyItems.Length} ms={verifyPerf.ElapsedMilliseconds}");
            state.ProgressStep = 44; ApplyCoreReport(state, "Ověření", "Read-back hlavních Adaptive CPU V3 hodnot je v pořádku.", 96);

            (state.GuardCommitted, var result) = await PersistPerformanceProfileAsync(state.Adaptive, ct, state.Vendor, state.Cpu, state.Mobile, state.Epp, state.NewGuid, state.CreatedNew, state.DuplicateGuids, state.Progress).ConfigureAwait(false);
            return result;
    }

}
