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
    private void MaybeWriteStatus(AdaptivePowerRuntimeStatus status)
    {
        AdaptivePowerStatusKey criticalKey = AdaptivePowerStatusKey.From(status);
        DateTime now = DateTime.UtcNow;
        if (!ShouldWriteAdaptiveStatus(_lastCriticalStatusKey, criticalKey, _lastStatusWriteUtc, now))
            return;
        if (!IsStatusWriteRetryDue(now, _lastStatusFailureUtc))
            return;

        try
        {
            AtomicFileService.WriteText(
                StatusPath,
                JsonSerializer.Serialize(status));
            _lastStatusWriteUtc = now;
            _lastStatusFailureUtc = DateTime.MinValue;
            _lastCriticalStatusKey = criticalKey;
        }
        catch (Exception ex)
        {
            _lastStatusFailureUtc = now;
            if (IsStatusWriteErrorLogDue(now, _lastStatusErrorLogUtc))
            {
                _lastStatusErrorLogUtc = now;
                LogService.Error("power", "Adaptive runtime status write failed", ex);
            }
        }
    }

    internal static bool IsStatusWriteRetryDue(
        DateTime nowUtc,
        DateTime lastFailureUtc) =>
        RustNativeCore.PowerWallClockDue(nowUtc, lastFailureUtc, TimeSpan.FromSeconds(30));

    internal static bool IsStatusWriteErrorLogDue(DateTime nowUtc, DateTime lastLogUtc) =>
        RustNativeCore.PowerWallClockDue(nowUtc, lastLogUtc, TimeSpan.FromMinutes(5));

    private RuntimeMode ChooseMode(
        double load,
        double rawLoad,
        bool realIdle,
        bool userInputIdle,
        bool gameActive,
        bool aiSmartEnabled,
        AiSmartRuntimeDecision aiDecision,
        double? packagePowerW,
        double? clockMHz,
        AiWorkloadClass workload)
    {
        DateTime now = DateTime.UtcNow;
        var input = new RustNativeCore.PowerModeInput
        {
            Load = load,
            RawLoad = rawLoad,
            PackagePower = packagePowerW.GetValueOrDefault(),
            Clock = clockMHz ?? double.NaN,
            PredictedTemperature = aiDecision.PredictedTemp10s,
            Confidence = aiDecision.Confidence,
            Anomaly = aiDecision.AnomalyScore,
            LastIdleExitTicks = _lastIdleExitUtc.Ticks,
            LastTransitionTicks = _lastModeTransitionUtc.Ticks,
            NowTicks = now.Ticks,
            Workload = (int)workload,
            Mode = (int)_mode,
            GameActive = (byte)(gameActive ? 1 : 0),
            RealIdle = (byte)(realIdle ? 1 : 0),
            UserInputIdle = (byte)(userInputIdle ? 1 : 0),
            SmartEnabled = (byte)(aiSmartEnabled ? 1 : 0),
            PreferIdle = (byte)(aiDecision.PreferIdle ? 1 : 0),
            PackagePowerPresent = (byte)(packagePowerW.HasValue ? 1 : 0),
            LastIdleExitKind = (byte)_lastIdleExitUtc.Kind,
            LastTransitionKind = (byte)_lastModeTransitionUtc.Kind,
            NowKind = (byte)now.Kind
        };
        var state = new RustNativeCore.PowerModeState
        {
            PerformanceVotes = _performanceVotes,
            IdleVotes = _idleVotes,
            ExitVotes = _exitPerformanceVotes,
            ThermalVotes = _thermalGuardVotes,
            DeferredTransitions = _deferredOrdinaryTransitions
        };
        RuntimeMode result = (RuntimeMode)RustNativeCore.ChoosePowerMode(input, ref state);
        _performanceVotes = state.PerformanceVotes;
        _idleVotes = state.IdleVotes;
        _exitPerformanceVotes = state.ExitVotes;
        _thermalGuardVotes = state.ThermalVotes;
        _deferredOrdinaryTransitions = state.DeferredTransitions;
        return result;
    }

    private static (int Epp, int Boost) GetModeValues(RuntimeMode mode) =>
        RustNativeCore.PowerModeValues((int)mode);

    // Rust počítá dec_time v násobcích perf_check_ms, takže setrvačnost držení
    // taktu zůstává v řádu desítek ms i při kratším kroku. CoreMin se mění podle
    // režimu (Idle nechává jádra spát v C6, Balanced drží 1 CCX, Performance na
    // desktopu odparkuje 100 % jader pro stabilní 1% low FPS).
    private static AdaptiveRampTargets ComputeRampTargets(
        int baseIncThreshold, int basePerfCheckMs, int baseCoreMin, bool mobile, RuntimeMode mode)
    {
        // Součet a rozdíl vedeme v longu, aby se chování nelišilo ani při
        // extrémních hodnotách profilu (Rust používá saturating aritmetiku).
        return mode switch
        {
            RuntimeMode.Idle => new(
                (int)Math.Min((long)baseIncThreshold + 15, 40),
                (int)Math.Min((long)basePerfCheckMs * 2, 30),
                1,
                Math.Min(baseCoreMin, 25)),
            RuntimeMode.Performance => new(
                (int)Math.Max((long)baseIncThreshold - 10, 6),
                (int)Math.Max((long)basePerfCheckMs - 5, 10),
                6,
                mobile ? Math.Max(baseCoreMin, 50) : 100),
            _ => new(baseIncThreshold, basePerfCheckMs, 3, baseCoreMin),
        };
    }

    internal static string RunAdaptiveRampTargetsSmoke()
    {
        // Základ desktopového profilu Ryzen 3000/5000 (3700X): práh 20, krok 15 ms, coreMin 50 %.
        var idle = ComputeRampTargets(20, 15, 50, false, RuntimeMode.Idle);
        var balanced = ComputeRampTargets(20, 15, 50, false, RuntimeMode.Balanced);
        var unknown = ComputeRampTargets(20, 15, 50, false, RuntimeMode.Unknown);
        var performance = ComputeRampTargets(20, 15, 50, false, RuntimeMode.Performance);
        var notebook = ComputeRampTargets(25, 20, 10, true, RuntimeMode.Performance);
        var tinyStep = ComputeRampTargets(6, 10, 100, false, RuntimeMode.Performance);
        if (idle != new AdaptiveRampTargets(35, 30, 1, 25) ||
            balanced != new AdaptiveRampTargets(20, 15, 3, 50) ||
            unknown != balanced ||
            performance != new AdaptiveRampTargets(10, 10, 6, 100) ||
            notebook != new AdaptiveRampTargets(15, 15, 6, 50) ||
            tinyStep != new AdaptiveRampTargets(6, 10, 6, 100))
            throw new InvalidOperationException("Adaptive ramp target mapping regression.");
        // Okno držení taktu musí zůstat v řádu desítek milisekund bez ohledu na
        // režim, jinak by kratší kontrolní krok způsobil mikro-zásekky.
        double idleHold = idle.PerfCheckMs * idle.DecTime;
        double balancedHold = balanced.PerfCheckMs * balanced.DecTime;
        double performanceHold = performance.PerfCheckMs * performance.DecTime;
        if (idleHold > 35 || balancedHold is < 40 or > 100 || performanceHold is < 40 or > 100)
            throw new InvalidOperationException("Adaptive ramp clock-hold window regression.");
        return $"ADAPTIVE_RAMP_TARGETS_SMOKE_OK idle={idle} balanced={balanced} " +
            $"performance={performance} notebookPerformance={notebook} " +
            $"floorPreserved={tinyStep.PerfCheckMs == 10 && tinyStep.IncThreshold == 6} " +
            $"holdMs={idleHold:F0}/{balancedHold:F0}/{performanceHold:F0}";
    }

    private static AdaptiveRampTargets RampTargetsFor(RuntimeMode mode)
    {
        var profile = AdaptiveProfileSnapshot.Value;
        return ComputeRampTargets(profile.IncThreshold, profile.PerfCheckMs, profile.CoreMin, profile.Mobile, mode);
    }

    // Shared catalog avoids allocating a new 14-entry tuple array per self-heal pass.
    private static readonly (string Setting, int? Value, string Name)[] BasePowerSettings =
        {
            ("893dee8e-2bef-41e0-89c6-b55d0929964c", 5, "cpu-min"),
            ("bc5038f7-23e0-4960-96da-33abaf5935ec", 100, "cpu-max"),
            ("8baa4a8a-14c6-4451-8e8b-14bdbd197537", 1, "cppc"),
            ("5d76a2ca-e8c0-402f-a133-2158492d58ad", 0, "cpu-idle"),
            ("94d3a615-a899-4ac5-ae2b-e4d8f634367f", 1, "cooling"),
            ("0cc5b647-c1df-4637-891a-dec35c318583", null, "core-min"),
            ("ea062031-0e34-4ff1-9b6d-eb1059334028", 100, "core-max"),
            ("465e1f50-b610-473a-ab58-00d1077dc418", 2, "perf-inc-policy"),
            ("40fbefc7-2e9d-4d25-a185-0cfd8574bac6", null, "perf-dec-policy"),
            ("06cadf0e-64ed-448a-8927-ce7bf90eb35d", null, "perf-inc-threshold"),
            ("12a0ab44-fe28-4fa9-b3bd-4b64f44960a6", null, "perf-dec-threshold"),
            ("4d2b0152-7d5c-498b-88e2-34345392a2c5", null, "perf-check"),
            // Windows vyžadují za sebou jdoucí kroky nad prahem, než takt zvednou.
            // Jedna kontrola je nejrychlejší možný náběh; diktuje ho stejně
            // inc_threshold, takže kratší čas zvýšení nic neroztočí.
            ("984cf492-3bed-4488-a8f9-4286c97bf5aa", 1, "perf-inc-time"),
            ("d8edeb9b-95cf-4f95-a73c-b061973693c8", null, "perf-dec-time")
        };

    private static async Task<int> EnsureBaseSettingsAsync(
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

    // Testable coordination boundary. The same cross-process and in-process
    // ownership locks must cover each repair AND the /setactive refresh.
    internal static Task<int> RunBasePowerRepairTransactionAsync(
        string ownershipPath,
        Func<CancellationToken, Task<int>> repairs,
        Func<CancellationToken, Task> refresh,
        CancellationToken token = default,
        Func<bool>? stillActive = null)
    {
        ArgumentNullException.ThrowIfNull(repairs);
        ArgumentNullException.ThrowIfNull(refresh);
        return RunAiPowerTransactionAsync(ownershipPath, async ct =>
        {
            ct.ThrowIfCancellationRequested();
            // The caller checked its plan before waiting for ownership. Check
            // again inside the lease, or stale queued repairs may run later.
            if (stillActive is not null && !stillActive()) return 0;
            int repaired = await repairs(ct).ConfigureAwait(false);
            if (repaired > 0)
            {
                ct.ThrowIfCancellationRequested();
                // A user-selected plan switch must never be undone by this
                // delayed self-heal's /setactive refresh.
                if (stillActive is not null && !stillActive()) return 0;
                await refresh(ct).ConfigureAwait(false);
            }
            return repaired;
        }, token);
    }
}
