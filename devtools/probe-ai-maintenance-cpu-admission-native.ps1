param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
namespace SpankyhoOptimizer.Services
{
    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5500;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public enum AiWorkloadClass { Unknown, Idle, Background, Interactive, Game }

    public sealed class AdaptivePowerRuntimeStatus
    {
        public DateTime UpdatedUtc { get; set; }
        public bool GameActive { get; set; }
        public bool RealIdle { get; set; }
        public double LoadPercent { get; set; }
    }

    public static class AiCpuLoadSelectionPolicy
    {
        public static bool IsValid(double value) => double.IsFinite(value) && value >= 0 && value <= 100;
    }

    public static class AiSharedWorkloadPolicy
    {
        public static AiWorkloadClass Resolve(AdaptivePowerRuntimeStatus? status,
            bool realIdle, double loadPercent, DateTime nowUtc) =>
            realIdle && double.IsFinite(loadPercent) && loadPercent <= 3
                ? AiWorkloadClass.Idle : AiWorkloadClass.Unknown;
    }

    public sealed class AiSystemSmoothnessHealth
    {
        public AiSystemSmoothnessHealth(DateTime updatedUtc, string state,
            bool gameActive, bool dangerous)
        {
            UpdatedUtc = updatedUtc;
            State = state;
            GameActive = gameActive;
            Dangerous = dangerous;
        }
        public DateTime UpdatedUtc { get; }
        public string State { get; }
        public bool GameActive { get; }
        public bool Dangerous { get; }
    }

    public static class AiSystemSmoothnessGuardService
    {
        public static int Calls;
        public static bool ThrowOnCall;
        public static bool DangerousAfterApplying(AiSystemSmoothnessHealth? smooth, DateTime nowUtc)
        {
            Calls++;
            if (ThrowOnCall) throw new InvalidOperationException("Danger check must be short-circuited.");
            return smooth!.Dangerous;
        }
    }

    public static class AiMaintenanceTrialConsistencyPolicy
    {
        public static bool MustRestoreForWorkload(AiWorkloadClass workload, bool gameActive) =>
            gameActive || workload == AiWorkloadClass.Unknown ||
            workload == AiWorkloadClass.Interactive || workload == AiWorkloadClass.Game;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AiMaintenanceCpuAdmissionPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiMaintenanceCpuAdmission.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Services;

public static class AiMaintenanceCpuAdmissionProbe
{
    private static int _comparisons;
    private static int _boundaries;
    private static readonly DateTime Now = new(2026, 11, 24, 22, 0, 0, DateTimeKind.Utc);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_maintenance_cpu_admission", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_admission(int operation, int a, int b, int c, int d, int e);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiMaintenanceCpuAdmissionAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios();
        int boundaries = Boundaries();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        int shortCircuits = ShortCircuits();
        return FormattableString.Invariant($"AI_MAINTENANCE_CPU_ADMISSION_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} shortCircuits={shortCircuits}");
    }

    private static int WrapperScenarios()
    {
        bool[] flags = { false, true };
        int scenarios = 0;
        foreach (bool a in flags)
        foreach (bool b in flags)
        foreach (bool c in flags)
        {
            Compare(ManagedMayAccrue(a, b, c), WrapperMayAccrue(a, b, c), "wrapper quiet evidence");
            Compare(ManagedMayStart(a, b), WrapperMayStart(a, b), "wrapper optional work");
            scenarios += 2;
        }
        foreach (bool cpu in flags)
        foreach (bool ai in flags)
        {
            Compare(ManagedMayQueue(cpu, ai), WrapperMayQueue(cpu, ai), "wrapper queue tweaks");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (bool ai in flags)
        foreach (bool recovery in flags)
        {
            Compare(ManagedMayQueueDuringRecovery(cpu, ai, recovery),
                WrapperMayQueueDuringRecovery(cpu, ai, recovery), "wrapper recovery queue");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (bool present in flags)
        foreach (bool normal in flags)
        foreach (bool game in flags)
        foreach (bool dangerous in flags)
        {
            Compare(cpu && present && normal && !game && !dangerous,
                WrapperTrialSafety(cpu, present, normal, game, dangerous), "wrapper trial safety");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (bool pending in flags)
        foreach (bool services in flags)
        foreach (bool tasks in flags)
        foreach (bool devices in flags)
        {
            Compare(!cpu && pending && services && tasks && devices,
                WrapperRecoveryOnly(cpu, pending, services, tasks, devices), "wrapper recovery only");
            scenarios++;
        }
        AiWorkloadClass[] workloads =
        {
            AiWorkloadClass.Unknown, AiWorkloadClass.Idle, AiWorkloadClass.Background,
            AiWorkloadClass.Interactive, AiWorkloadClass.Game
        };
        foreach (bool cpu in flags)
        foreach (AiWorkloadClass workload in workloads)
        foreach (bool game in flags)
        foreach (bool trusted in flags)
        foreach (bool idle in flags)
        {
            Compare(ManagedMustRestore(cpu, workload, game, trusted, idle),
                WrapperMustRestore(cpu, workload, game, trusted, idle), "wrapper restore trial");
            scenarios++;
        }
        int[] ordinary = { int.MinValue, -1, 0, 4, 5, 6, 45, 239, 240, 241, int.MaxValue };
        foreach (int seconds in ordinary)
        foreach (bool cpu in flags)
        foreach (bool pending in flags)
        foreach (bool recovery in flags)
        {
            Compare(ManagedTick(seconds, cpu, pending, recovery),
                WrapperTick(seconds, cpu, pending, recovery), "wrapper tick interval");
            scenarios++;
        }
        return scenarios;
    }

    private static int PolicyScenarios()
    {
        bool[] flags = { false, true };
        AiWorkloadClass[] workloads =
        {
            AiWorkloadClass.Unknown, AiWorkloadClass.Idle, AiWorkloadClass.Background,
            AiWorkloadClass.Interactive, AiWorkloadClass.Game, (AiWorkloadClass)99
        };
        AiSystemSmoothnessHealth?[] smoothness =
        {
            null,
            new(Now.AddSeconds(-1), "Normal", false, false),
            new(Now.AddSeconds(-1), "Normal", false, true),
            new(Now.AddSeconds(-1), "Normal", true, false),
            new(Now.AddSeconds(-1), "Pressured", false, false)
        };
        int scenarios = 0;
        foreach (bool a in flags)
        foreach (bool b in flags)
        foreach (bool c in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MayAccrueQuietEvidence(a, b, c)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.MayAccrueQuietEvidence(a, b, c)), "policy quiet evidence");
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MayStartOptionalWork(a, b)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.MayStartOptionalWork(a, b)), "policy optional work");
            scenarios += 2;
        }
        foreach (bool cpu in flags)
        foreach (bool ai in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MayQueueTweaks(cpu, ai)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.MayQueueTweaks(cpu, ai)), "policy queue tweaks");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (bool ai in flags)
        foreach (bool recovery in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MayQueueTweaksDuringRecovery(cpu, ai, recovery)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.MayQueueTweaksDuringRecovery(cpu, ai, recovery)), "policy recovery queue");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (bool pending in flags)
        foreach (bool services in flags)
        foreach (bool tasks in flags)
        foreach (bool devices in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.RecoveryOnlyWithoutDiscovery(cpu, pending, services, tasks, devices)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.RecoveryOnlyWithoutDiscovery(cpu, pending, services, tasks, devices)), "policy recovery only");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (AiSystemSmoothnessHealth? smooth in smoothness)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(cpu, smooth, Now)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(cpu, smooth, Now)), "policy trial safety");
            scenarios++;
        }
        foreach (bool cpu in flags)
        foreach (AiWorkloadClass workload in workloads)
        foreach (bool game in flags)
        foreach (AiSystemSmoothnessHealth? smooth in smoothness)
        foreach (bool idle in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(cpu, workload, game, smooth, Now, idle)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(cpu, workload, game, smooth, Now, idle)), "policy restore trial");
            scenarios++;
        }
        int[] ordinary = { int.MinValue, -1, 0, 4, 5, 6, 45, 239, 240, 241, int.MaxValue };
        foreach (int seconds in ordinary)
        foreach (bool cpu in flags)
        foreach (bool pending in flags)
        foreach (bool recovery in flags)
        {
            Compare(WithFallback(() => AiMaintenanceCpuAdmissionPolicy.TickInterval(seconds, cpu, pending, recovery)),
                WithNative(() => AiMaintenanceCpuAdmissionPolicy.TickInterval(seconds, cpu, pending, recovery)), "policy tick interval");
            scenarios++;
        }
        return scenarios;
    }

    private static int Boundaries()
    {
        _boundaries++;
        Compare(true, WrapperMayAccrue(true, true, false), "quiet evidence requires all three");
        _boundaries++;
        Compare(true, WrapperMayQueue(false, false), "AI off still queues owned rollback");
        _boundaries++;
        Compare(true, WrapperRecoveryOnly(false, true, true, true, true), "recovery-only full scope");
        _boundaries++;
        Compare(false, WrapperTrialSafety(true, true, true, false, true), "dangerous smoothness is not trusted");
        _boundaries++;
        Compare(true, WrapperMustRestore(true, AiWorkloadClass.Background, false, false, true), "untrusted trial restores");
        _boundaries++;
        Compare(true, WrapperMustRestore(true, AiWorkloadClass.Background, false, true, false), "active input restores");
        _boundaries++;
        Compare(5, WrapperTick(4, true, false, false), "ordinary interval lower clamp");
        _boundaries++;
        Compare(240, WrapperTick(241, true, false, false), "ordinary interval upper clamp");
        _boundaries++;
        Compare(5, WrapperTick(240, true, false, true), "recovery overrides ordinary interval");
        _boundaries++;
        Compare(5, WrapperTick(240, false, true, false), "CPU outage with pending trial overrides interval");
        return _boundaries;
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (int operation in new[] { -1, 0, 9, int.MaxValue })
        {
            Require(raw_admission(operation, 0, 0, 0, 0, 0) == -1, $"unknown operation {operation}");
            count++;
        }
        int[][] baselines =
        {
            new[] { 1, 1, 1, 1, 0, 0 },
            new[] { 2, 1, 1, 0, 0, 0 },
            new[] { 3, 1, 1, 1, 0, 0 },
            new[] { 4, 1, 2, 0, 1, 1 },
            new[] { 5, 0, 1, 1, 1, 1 },
            new[] { 6, 1, 0, 0, 0, 0 },
            new[] { 7, 1, 0, 0, 0, 0 },
            new[] { 8, 45, 1, 0, 0, 0 }
        };
        int[][] flagIndexes =
        {
            new[] { 1, 2, 3 }, new[] { 1, 2 }, new[] { 1, 2, 3, 4, 5 },
            new[] { 1, 3, 4, 5 }, new[] { 1, 2, 3, 4, 5 }, new[] { 1, 2 },
            new[] { 1, 2, 3 }, new[] { 2, 3, 4 }
        };
        for (int op = 0; op < baselines.Length; op++)
        {
            foreach (int invalid in new[] { 2, 255 })
            foreach (int index in flagIndexes[op])
            {
                int[] args = (int[])baselines[op].Clone();
                args[index] = invalid;
                Require(raw_admission(args[0], args[1], args[2], args[3], args[4], args[5]) == -1,
                    $"operation {op + 1} flag {index}");
                count++;
            }
        }
        foreach (int workload in new[] { -1, 5, 99, int.MaxValue })
        {
            Require(raw_admission(4, 1, workload, 0, 1, 1) == -1, $"invalid workload {workload}");
            count++;
        }
        Require(raw_admission(1, 1, 1, 0, 1, 0) == -1, "unused d");
        Require(raw_admission(2, 1, 1, 1, 0, 0) == -1, "unused c");
        Require(raw_admission(6, 1, 0, 0, 1, 0) == -1, "unused d");
        Require(raw_admission(7, 1, 0, 0, 0, 1) == -1, "unused e");
        Require(raw_admission(8, 45, 1, 0, 0, 1) == -1, "unused e");
        count += 5;
        Require(raw_admission(8, int.MinValue, 1, 0, 0, 0) == 5, "minimum interval clamps");
        Require(raw_admission(8, int.MaxValue, 1, 0, 0, 0) == 240, "maximum interval clamps");
        count += 2;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        RustNativeCore.ProbeAvailable = false;
        try { ComparePolicyFallback(); count++; }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_aiMaintenanceCpuAdmissionAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try { ComparePolicyFallback(); count++; }
        finally { RustNativeCore.ProbeVersion = abi; field.SetValue(null, original); }

        field.SetValue(null, 0);
        try { ComparePolicyFallback(); count++; }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static void ComparePolicyFallback()
    {
        bool savedAvailable = RustNativeCore.ProbeAvailable;
        int savedVersion = RustNativeCore.ProbeVersion;
        FieldInfo field = typeof(RustNativeCore).GetField("_aiMaintenanceCpuAdmissionAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int savedCache = (int)field.GetValue(null)!;
        var smooth = new AiSystemSmoothnessHealth(Now.AddSeconds(-1), "Normal", false, false);
        try
        {
            RustNativeCore.ProbeAvailable = false;
            bool quiet = AiMaintenanceCpuAdmissionPolicy.MayAccrueQuietEvidence(true, true, false);
            bool queue = AiMaintenanceCpuAdmissionPolicy.MayQueueTweaks(false, false);
            bool safety = AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, smooth, Now);
            bool restore = AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, AiWorkloadClass.Background, false, smooth, Now, true);
            bool recoveryOnly = AiMaintenanceCpuAdmissionPolicy.RecoveryOnlyWithoutDiscovery(false, true, true, true, true);
            bool optional = AiMaintenanceCpuAdmissionPolicy.MayStartOptionalWork(true, false);
            bool recoveryQueue = AiMaintenanceCpuAdmissionPolicy.MayQueueTweaksDuringRecovery(false, false, true);
            TimeSpan tick = AiMaintenanceCpuAdmissionPolicy.TickInterval(45, true, false, false);

            RustNativeCore.ProbeAvailable = savedAvailable;
            RustNativeCore.ProbeVersion = savedVersion;
            field.SetValue(null, savedCache);
            Compare(quiet, AiMaintenanceCpuAdmissionPolicy.MayAccrueQuietEvidence(true, true, false), "fallback quiet");
            Compare(queue, AiMaintenanceCpuAdmissionPolicy.MayQueueTweaks(false, false), "fallback queue");
            Compare(safety, AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, smooth, Now), "fallback safety");
            Compare(restore, AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, AiWorkloadClass.Background, false, smooth, Now, true), "fallback restore");
            Compare(recoveryOnly, AiMaintenanceCpuAdmissionPolicy.RecoveryOnlyWithoutDiscovery(false, true, true, true, true), "fallback recovery only");
            Compare(optional, AiMaintenanceCpuAdmissionPolicy.MayStartOptionalWork(true, false), "fallback optional");
            Compare(recoveryQueue, AiMaintenanceCpuAdmissionPolicy.MayQueueTweaksDuringRecovery(false, false, true), "fallback recovery queue");
            Compare(tick, AiMaintenanceCpuAdmissionPolicy.TickInterval(45, true, false, false), "fallback tick");
        }
        finally
        {
            RustNativeCore.ProbeAvailable = savedAvailable;
            RustNativeCore.ProbeVersion = savedVersion;
            field.SetValue(null, savedCache);
        }
    }

    private static int ShortCircuits()
    {
        int count = 0;
        var smooth = new AiSystemSmoothnessHealth(Now.AddSeconds(-1), "Normal", false, true);
        foreach (bool native in new[] { false, true })
        {
            AiSystemSmoothnessGuardService.Calls = 0;
            AiSystemSmoothnessGuardService.ThrowOnCall = true;
            Compare(true, native
                ? WithNative(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, AiWorkloadClass.Background, false, smooth, Now, false))
                : WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, AiWorkloadClass.Background, false, smooth, Now, false)),
                "active input short-circuit");
            Require(AiSystemSmoothnessGuardService.Calls == 0, "active input danger call");
            count++;

            foreach (AiWorkloadClass workload in new[]
                { AiWorkloadClass.Unknown, AiWorkloadClass.Interactive, AiWorkloadClass.Game })
            {
                AiSystemSmoothnessGuardService.Calls = 0;
                Compare(true, native
                    ? WithNative(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, workload, false, smooth, Now, true))
                    : WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(true, workload, false, smooth, Now, true)),
                    "interactive workload short-circuit");
                Require(AiSystemSmoothnessGuardService.Calls == 0, "interactive workload danger call");
                count++;
            }

            AiSystemSmoothnessGuardService.Calls = 0;
            Compare(true, native
                ? WithNative(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(false, AiWorkloadClass.Background, false, smooth, Now, true))
                : WithFallback(() => AiMaintenanceCpuAdmissionPolicy.MustRestoreTrial(false, AiWorkloadClass.Background, false, smooth, Now, true)),
                "missing CPU short-circuit");
            Require(AiSystemSmoothnessGuardService.Calls == 0, "missing CPU danger call");
            count++;

            var mismatched = new AiSystemSmoothnessHealth(Now.AddSeconds(-1), "Pressured", false, true);
            AiSystemSmoothnessGuardService.Calls = 0;
            Compare(false, native
                ? WithNative(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, mismatched, Now))
                : WithFallback(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, mismatched, Now)),
                "shape mismatch short-circuit");
            Require(AiSystemSmoothnessGuardService.Calls == 0, "shape mismatch danger call");
            count++;

            AiSystemSmoothnessGuardService.Calls = 0;
            AiSystemSmoothnessGuardService.ThrowOnCall = false;
            Compare(false, native
                ? WithNative(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, smooth, Now))
                : WithFallback(() => AiMaintenanceCpuAdmissionPolicy.HasTrustedTrialSafetyEvidence(true, smooth, Now)),
                "dangerous evidence verdict");
            Require(AiSystemSmoothnessGuardService.Calls == 1, "danger check runs once");
            count++;
        }
        AiSystemSmoothnessGuardService.ThrowOnCall = false;
        return count;
    }

    private static bool ManagedMayAccrue(bool comparable, bool idle, bool recovery) =>
        comparable && idle && !recovery;
    private static bool ManagedMayQueue(bool cpu, bool ai) => cpu || !ai;
    private static bool ManagedMayStart(bool ai, bool recovery) => ai && !recovery;
    private static bool ManagedMayQueueDuringRecovery(bool cpu, bool ai, bool recovery) =>
        (!recovery || !ai) && (cpu || !ai);
    private static bool ManagedRestore(AiWorkloadClass workload, bool game) =>
        game || workload == AiWorkloadClass.Unknown ||
        workload == AiWorkloadClass.Interactive || workload == AiWorkloadClass.Game;
    private static bool ManagedMustRestore(bool cpu, AiWorkloadClass workload,
        bool game, bool trusted, bool idle) =>
        !idle || !cpu || ManagedRestore(workload, game) || !trusted;
    private static int ManagedTick(int ordinary, bool cpu, bool pending, bool recovery) =>
        recovery || (!cpu && pending) ? 5 : Math.Clamp(ordinary, 5, 240);

    private static bool WrapperMayAccrue(bool a, bool b, bool c)
    {
        if (!RustNativeCore.TryAiMaintenanceMayAccrueQuietEvidence(a, b, c, out bool value)) throw new InvalidOperationException("Quiet wrapper fell back.");
        return value;
    }
    private static bool WrapperMayQueue(bool cpu, bool ai)
    {
        if (!RustNativeCore.TryAiMaintenanceMayQueueTweaks(cpu, ai, out bool value)) throw new InvalidOperationException("Queue wrapper fell back.");
        return value;
    }
    private static bool WrapperTrialSafety(bool cpu, bool present, bool normal, bool game, bool dangerous)
    {
        if (!RustNativeCore.TryAiMaintenanceTrialSafetyTrusted(cpu, present, normal, game, dangerous, out bool value)) throw new InvalidOperationException("Safety wrapper fell back.");
        return value;
    }
    private static bool WrapperMustRestore(bool cpu, AiWorkloadClass workload, bool game, bool trusted, bool idle)
    {
        if (!RustNativeCore.TryAiMaintenanceMustRestoreTrial(cpu, workload, game, trusted, idle, out bool value)) throw new InvalidOperationException("Restore wrapper fell back.");
        return value;
    }
    private static bool WrapperRecoveryOnly(bool cpu, bool pending, bool services, bool tasks, bool devices)
    {
        if (!RustNativeCore.TryAiMaintenanceRecoveryOnlyWithoutDiscovery(cpu, pending, services, tasks, devices, out bool value)) throw new InvalidOperationException("Recovery wrapper fell back.");
        return value;
    }
    private static bool WrapperMayStart(bool ai, bool recovery)
    {
        if (!RustNativeCore.TryAiMaintenanceMayStartOptionalWork(ai, recovery, out bool value)) throw new InvalidOperationException("Optional wrapper fell back.");
        return value;
    }
    private static bool WrapperMayQueueDuringRecovery(bool cpu, bool ai, bool recovery)
    {
        if (!RustNativeCore.TryAiMaintenanceMayQueueTweaksDuringRecovery(cpu, ai, recovery, out bool value)) throw new InvalidOperationException("Recovery queue wrapper fell back.");
        return value;
    }
    private static int WrapperTick(int ordinary, bool cpu, bool pending, bool recovery)
    {
        if (!RustNativeCore.TryAiMaintenanceTickIntervalSeconds(ordinary, cpu, pending, recovery, out int value)) throw new InvalidOperationException("Tick wrapper fell back.");
        return value;
    }

    private static T WithNative<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = true;
        return policy();
    }
    private static T WithFallback<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = false;
        try { return policy(); }
        finally { RustNativeCore.ProbeAvailable = true; }
    }
    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"CPU admission mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }
    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"CPU admission raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiMaintenanceCpuAdmissionProbe]::Run()
