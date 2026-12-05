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
    internal static bool CanReuseEppStatusRead(bool readKnown, bool mutationAttempted,
        string? statusGuid, string? preflightGuid) =>
        RustNativeCore.PowerStatusReuse(readKnown, mutationAttempted, statusGuid, preflightGuid);

    // Same native preflight/plan/mutation safety contract applies to Boost.
    // The value MUST be read again after any attempted power change.
    internal static bool CanReuseBoostStatusRead(bool readKnown, bool mutationAttempted,
        string? statusGuid, string? preflightGuid) =>
        CanReuseEppStatusRead(readKnown, mutationAttempted, statusGuid, preflightGuid);

    internal static string RunEppStatusReadPolicySmoke()
    {
        const string plan = "a1b2-c3d4";
        if (!CanReuseEppStatusRead(true, false, plan, plan.ToUpperInvariant()) ||
            CanReuseEppStatusRead(false, false, plan, plan) ||
            CanReuseEppStatusRead(true, true, plan, plan) ||
            CanReuseEppStatusRead(true, false, plan, "other-plan") ||
            CanReuseEppStatusRead(true, false, "", plan) ||
            CanReuseEppStatusRead(true, false, plan, null))
            throw new InvalidOperationException("EPP status read-after-mutation/plan switch safety regression.");
        return "ADAPTIVE_EPP_STATUS_REUSE_SMOKE_OK unchangedPlanReuse=true " +
            "failedWriteForcesRefresh=true planChangeForcesRefresh=true unknownForcesRefresh=true";
    }

    public static bool IsStatusFresh(
        AdaptivePowerRuntimeStatus? status,
        DateTime nowUtc,
        TimeSpan? maximumAge = null) =>
        RustNativeCore.PowerStatusFresh(status, nowUtc, maximumAge);

    public static AdaptivePowerRuntimeStatus? ReadStatus()
    {
        try
        {
            string path = AdaptivePowerRuntimePathPolicy.ResolveLoadPath();
            return StatusReadCache.Read(path);
        }
        catch
        {
            return null;
        }
    }

    // The foreground app needs immediate mode/game/EPP transitions, not a
    // new atomic JSON file every time the busiest process name fluctuates.
    internal static bool ShouldWriteAdaptiveStatus(AdaptivePowerStatusKey? previousCriticalKey,
        AdaptivePowerStatusKey nextCriticalKey, DateTime lastWriteUtc, DateTime nowUtc) =>
        RustNativeCore.PowerStatusWriteDue(previousCriticalKey != nextCriticalKey, lastWriteUtc, nowUtc);

    internal static string RunAdaptiveStatusHotpathSmoke()
    {
        // Test current/legacy source selection without any disk writes.
        _ = AdaptivePowerRuntimePathPolicy.RunFunctionalSmoke();
        // A jittering blocker alone must not trigger 120 atomic file writes.
        // A mode or game-state change must still publish immediately.
        DateTime start = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        var steady = new AdaptivePowerStatusKey("Balanced", false, false, 20, 4, "Stable");
        AdaptivePowerStatusKey? current = null;
        DateTime last = DateTime.MinValue;
        int writes = 0;
        for (int i = 0; i < 120; i++)
        {
            DateTime now = start.AddSeconds(i);
            if (!ShouldWriteAdaptiveStatus(current, steady, last, now)) continue;
            current = steady;
            last = now;
            writes++;
        }
        if (writes != 24 ||
            ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(4)) ||
            !ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(5)) ||
            !ShouldWriteAdaptiveStatus(steady,
                new AdaptivePowerStatusKey("Performance", true, false, 12, 4, "Stable"),
                start, start.AddSeconds(1)) ||
            !ShouldWriteAdaptiveStatus(steady, steady, start, start.AddSeconds(-1)))
            throw new InvalidOperationException("Adaptive status I/O pacing or critical-transition regression.");
        // Read-only same-host comparison. No settings/file mutations.
        const int samples = 240;
        var status = ReadStatus();
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        long clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++) _ = ReadStatus();
        double diskMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long diskBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
            _ = IsStatusFresh(status, DateTime.UtcNow);
        double memoryMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long memoryBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        return $"ADAPTIVE_STATUS_IO_SMOKE_OK jitterWritesOld=120 jitterWritesNew={writes} " +
            $"criticalImmediate=true samples={samples} fileReadMs={diskMs:F3} " +
            $"sameAgentMs={memoryMs:F3} fileReadAllocB={diskBytes} sameAgentAllocB={memoryBytes} " +
            $"statusPresent={status != null}";
    }

    // Read-only baseline comparison on the same machine: old duplicate
    // scheme/config metadata reads vs one snapshot shared within one tick.
    internal static string RunAdaptiveSharedTickSmoke()
    {
        const int cycles = 180;
        var config = AiSystemResourceManagerService.LoadConfig();
        bool active = TryGetActiveSpankyScheme(out string? guid);
        if (config == null || (active && string.IsNullOrWhiteSpace(guid)))
            throw new InvalidOperationException("Power-plan/config query returned invalid state.");
        for (int i = 0; i < 8; i++) _ = TryGetActiveSpankyScheme(out _);

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        long clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            _ = TryGetActiveSpankyScheme(out _);
            _ = TryGetActiveSpankyScheme(out _);
            _ = TryGetActiveSpankyScheme(out _);
            _ = AiSystemResourceManagerService.LoadConfig();
            _ = AiSystemResourceManagerService.LoadConfig();
        }
        double oldMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        clock = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            bool once = TryGetActiveSpankyScheme(out string? plan);
            var sameTick = AiSystemResourceManagerService.LoadConfig();
            // Consumers use the same immutable snapshot, not another disk
            // metadata query. An actual power mutation still revalidates.
            bool reused = once && !string.IsNullOrWhiteSpace(plan);
            _ = reused;
            _ = sameTick.PowerPlanEnabled;
        }
        double newMs = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        return $"ADAPTIVE_SHARED_TICK_SMOKE_OK cycles={cycles} " +
            $"originalPlanQueries={cycles * 3} optimizedPlanQueries={cycles} " +
            $"originalConfigReads={cycles * 2} optimizedConfigReads={cycles} " +
            $"originalMs={oldMs:F3} optimizedMs={newMs:F3} " +
            $"originalAllocatedB={oldBytes} optimizedAllocatedB={newBytes} " +
            $"spankyPlanActive={active}";
    }

    // A/B of the exact read-only Windows registry operation eliminated from
    // the normal AI EPP tick. Power mutation still performs its own verified
    // re-read under AiPowerGate, and disabled AI never touches live settings.
    internal static string RunEppSameTickReuseSmoke()
    {
        if (!TryGetActiveSpankyScheme(out string? guid) || string.IsNullOrWhiteSpace(guid))
            return "ADAPTIVE_EPP_REGISTRY_REUSE_SMOKE_OK skipped=no-active-spanky-plan";

        const int cycles = 256;
        bool readable = TryReadAcSetting(guid, EppSetting, out _);
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            _ = TryReadAcSetting(guid, EppSetting, out _);
            _ = TryReadAcSetting(guid, EppSetting, out _);
        }
        double repeatedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long repeatedBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;

        startBytes = GC.GetAllocatedBytesForCurrentThread();
        start = Stopwatch.GetTimestamp();
        for (int i = 0; i < cycles; i++)
        {
            bool known = TryReadAcSetting(guid, EppSetting, out int first);
            // Identical native snapshot is reused by the mode-selection
            // preflight; fresh read-back is still required before writes.
            int reused = first;
            _ = known && reused >= 0;
        }
        double reusedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long reusedBytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        return $"ADAPTIVE_EPP_REGISTRY_REUSE_SMOKE_OK cycles={cycles} " +
            $"previousReads={cycles * 2} reusedReads={cycles} " +
            $"readable={readable} beforeMs={repeatedMs:F3} afterMs={reusedMs:F3} " +
            $"beforeAllocatedB={repeatedBytes} afterAllocatedB={reusedBytes} " +
            "mutations=0";
    }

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

    // Cíle náběhové rampy pro jeden zátěžový režim. Čistá funkce základního
    // profilu a režimu, bez přístupu k systému – proto ji lze porovnat se stejnou
    // funkcí na straně rustového hostitele (adaptive_power::profile::ramp_targets).
    internal readonly record struct AdaptiveRampTargets(int IncThreshold, int PerfCheckMs, int DecTime, int CoreMin);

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

    // Základ profilu zjišťuje hardware (přítomnost baterie, identifikace CPU).
    // Rust hostitel ho načítá jednou při startu, proto je cached i zde – a
    // hlavně: cíle rampy i self-heal musí vycházet ze stejného snapshotu, jinak
    // by dvě cesty léčily různé hodnoty a vzájemně si odporovaly.
    private static readonly Lazy<PerformanceProfilesService.AdaptivePowerProfile> AdaptiveProfileSnapshot =
        new(PerformanceProfilesService.GetAdaptivePowerProfile,
            LazyThreadSafetyMode.ExecutionAndPublication);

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
