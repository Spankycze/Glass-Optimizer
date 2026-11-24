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
        internal static int ProbeVersion = 0x000D5600;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
        private static int Flag(bool value) => value ? 1 : 0;

        [DllImport(DllName, EntryPoint = "spanky_ai_self_apply_workload_floor", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_workload_floor(int seconds, int workload);

        [DllImport(DllName, EntryPoint = "spanky_ai_workload_flags", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_workload_flags(int workload);

        [DllImport(DllName, EntryPoint = "spanky_smoothness_fresh", CallingConvention = CallingConvention.Cdecl)]
        private static extern int raw_smoothness_fresh(long updated, byte updatedKind,
            long now, byte nowKind, long limit);

        internal static int ProbeWorkloadFloor(int seconds, AiWorkloadClass workload)
        {
            if (!IsAvailable) throw new InvalidOperationException("Runtime policy unavailable.");
            return raw_workload_floor(seconds, (int)workload);
        }

        internal static bool ProbeBackgroundAllowed(AiWorkloadClass workload)
        {
            if (!IsAvailable) return false;
            int flags = raw_workload_flags((int)workload);
            return flags >= 0 && (flags & 2) != 0;
        }

        internal static bool ProbeFresh(DateTime updated, DateTime now, TimeSpan limit)
        {
            if (!IsAvailable)
                return updated.Kind == DateTimeKind.Utc && now.Kind == DateTimeKind.Utc &&
                    updated != default && limit >= TimeSpan.Zero && now >= updated &&
                    now - updated <= limit;
            return raw_smoothness_fresh(updated.Ticks, (byte)updated.Kind,
                now.Ticks, (byte)now.Kind, limit.Ticks) == 1;
        }
    }

    public enum AiWorkloadClass { Unknown, Idle, Background, Interactive, Game }

    public sealed record AiSystemSmoothnessHealth(
        DateTime UpdatedUtc, double CpuLoadPercent, double UsedRamPercent,
        double FreeRamGiB, string State, string Detail, bool GameActive);

    public static class AiSelfOptimizationPolicy
    {
        public static int ApplyWorkloadFloor(int seconds, AiWorkloadClass workload) =>
            RustNativeCore.ProbeWorkloadFloor(seconds, workload);
    }

    public static class AiCloudProfilePolicy
    {
        public static bool ShouldBackgroundSync(AiWorkloadClass workload) =>
            RustNativeCore.ProbeBackgroundAllowed(workload);
    }

    public static class AiSystemSmoothnessGuardService
    {
        public static int Calls;
        public static bool ThrowOnCall;
        public static bool IsFresh(DateTime updated, DateTime now, TimeSpan limit)
        {
            Calls++;
            if (ThrowOnCall) throw new InvalidOperationException("Freshness must be short-circuited.");
            return RustNativeCore.ProbeFresh(updated, now, limit);
        }
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AiAutomaticWorkloadSafetyPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AiAutomaticWorkloadSafety.cs'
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

public static class AiAutomaticWorkloadSafetyProbe
{
    private static int _comparisons;
    private static int _boundaries;
    private static readonly DateTime Now = new(2026, 11, 24, 23, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan FreshLimit = TimeSpan.FromSeconds(90);

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_ai_automatic_workload_safety", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_automatic(int operation, int a, int b, int c, int d, int e);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AiAutomaticWorkloadSafetyAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios(false) + PolicyScenarios(true);
        int boundaries = Boundaries();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        int shortCircuits = ShortCircuits();
        return FormattableString.Invariant($"AI_AUTOMATIC_WORKLOAD_SAFETY_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={boundaries} rawGuards={rawGuards} fallbacks={fallbacks} shortCircuits={shortCircuits}");
    }

    private static int WrapperScenarios()
    {
        int scenarios = 0;
        int[] seconds = { int.MinValue, -1, 0, 44, 45, 60, 179, 180, 239, 240, 241, int.MaxValue };
        bool[] flags = { false, true };
        foreach (int value in seconds)
        foreach (bool present in flags)
        foreach (bool fresh in flags)
        {
            if (!present && fresh) continue;
            foreach (int state in States(present))
            {
                int expected = ManagedInterval(value, present, fresh, state);
                Require(RustNativeCore.TryAiAutomaticMaintenanceIntervalSeconds(
                    value, present, fresh, state, out int actual) && actual == expected,
                    $"wrapper interval seconds={value} present={present} fresh={fresh} state={state}");
                scenarios++;
            }
        }
        foreach (bool background in flags)
        foreach (bool present in flags)
        foreach (bool fresh in flags)
        {
            if (!present && fresh) continue;
            foreach (bool game in flags)
            foreach (int state in States(present))
            {
                bool expected = background && present && fresh && state == 1 && !game;
                Require(RustNativeCore.TryAiAutomaticCanUploadOwnCloudProfile(
                    background, present, fresh, state, game, out bool actual) && actual == expected,
                    $"wrapper upload background={background} present={present} fresh={fresh} state={state} game={game}");
                scenarios++;
            }
        }
        return scenarios;
    }

    private static int PolicyScenarios(bool fallback)
    {
        SetFallback(fallback);
        int scenarios = 0;
        int[] seconds = { int.MinValue, -1, 0, 44, 45, 60, 119, 120, 179, 180, 239, 240, 241, int.MaxValue };
        AiWorkloadClass[] workloads =
        {
            AiWorkloadClass.Unknown, AiWorkloadClass.Idle, AiWorkloadClass.Background,
            AiWorkloadClass.Interactive, AiWorkloadClass.Game, (AiWorkloadClass)99
        };
        AiSystemSmoothnessHealth?[] smoothness = SmoothnessCases();
        foreach (int current in seconds)
        foreach (AiWorkloadClass workload in workloads)
        foreach (AiSystemSmoothnessHealth? smooth in smoothness)
        {
            Compare(ManagedPolicyInterval(current, workload, smooth),
                AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(current, workload, smooth, Now),
                $"policy interval current={current} workload={workload} state={smooth?.State ?? "<null>"}");
            Compare(ManagedPolicyUpload(workload, smooth),
                AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(workload, smooth, Now),
                $"policy upload workload={workload} state={smooth?.State ?? "<null>"}");
            scenarios += 2;
        }
        SetFallback(false);
        return scenarios;
    }

    private static int Boundaries()
    {
        _boundaries++;
        Compare(60, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal"), Now), "normal background interval");
        _boundaries++;
        Compare(120, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Interactive, Smooth(Now.AddSeconds(-1), "Normal"), Now), "interactive floor");
        _boundaries++;
        Compare(180, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Game, Smooth(Now.AddSeconds(-1), "Normal"), Now), "game floor");
        _boundaries++;
        Compare(240, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Disk latency"), Now), "pressure ceiling");
        _boundaries++;
        Compare(180, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Background, null, Now), "missing smoothness defers");
        _boundaries++;
        Compare(180, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
            60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-91), "Normal"), Now), "stale smoothness defers");
        _boundaries++;
        Compare(true, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
            AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal"), Now), "quiet own upload");
        _boundaries++;
        Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
            AiWorkloadClass.Game, Smooth(Now.AddSeconds(-1), "Normal"), Now), "game blocks upload");
        _boundaries++;
        Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
            AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Disk pressure"), Now), "pressure blocks upload");
        _boundaries++;
        Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
            AiWorkloadClass.Background, Smooth(Now.AddSeconds(-91), "Normal"), Now), "stale snapshot blocks upload");
        return _boundaries;
    }

    private static int RawGuards()
    {
        int count = 0;
        foreach (int operation in new[] { -1, 0, 3, int.MaxValue })
        {
            Require(raw_automatic(operation, 0, 0, 0, 0, 0) == -1, $"unknown operation {operation}");
            count++;
        }
        int[][] baselines =
        {
            new[] { 1, 60, 1, 1, 1, 0 },
            new[] { 2, 1, 1, 1, 1, 0 }
        };
        int[][] flagIndexes =
        {
            new[] { 2, 3 }, new[] { 1, 2, 3, 5 }
        };
        for (int op = 0; op < baselines.Length; op++)
        {
            foreach (int invalid in new[] { 2, 255 })
            foreach (int index in flagIndexes[op])
            {
                int[] args = (int[])baselines[op].Clone();
                args[index] = invalid;
                Require(raw_automatic(args[0], args[1], args[2], args[3], args[4], args[5]) == -1,
                    $"operation {op + 1} flag {index}");
                count++;
            }
            foreach (int invalidState in new[] { -2, 5, int.MaxValue })
            {
                int[] args = (int[])baselines[op].Clone();
                args[4] = invalidState;
                Require(raw_automatic(args[0], args[1], args[2], args[3], args[4], args[5]) == -1,
                    $"operation {op + 1} state {invalidState}");
                count++;
            }
        }
        Require(raw_automatic(1, 60, 0, 1, -1, 0) == -1, "absent fresh interval");
        Require(raw_automatic(1, 60, 0, 0, 0, 0) == -1, "absent coded interval");
        Require(raw_automatic(1, 60, 1, 0, -1, 0) == -1, "present absent interval");
        Require(raw_automatic(1, 60, 1, 1, 1, 1) == -1, "unused interval argument");
        Require(raw_automatic(2, 1, 0, 1, -1, 0) == -1, "absent fresh upload");
        Require(raw_automatic(2, 1, 0, 0, 0, 0) == -1, "absent coded upload");
        Require(raw_automatic(2, 1, 1, 0, -1, 0) == -1, "present absent upload");
        count += 7;
        Require(raw_automatic(1, int.MinValue, 1, 1, 1, 0) == 45, "minimum interval clamps");
        Require(raw_automatic(1, int.MaxValue, 1, 1, 1, 0) == 240, "maximum interval clamps");
        count += 2;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        FieldInfo field = CacheField();
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try { CompareFallbackCases(); count++; }
        finally { RustNativeCore.ProbeVersion = abi; field.SetValue(null, original); }

        field.SetValue(null, 0);
        try { CompareFallbackCases(); count++; }
        finally { field.SetValue(null, original); }

        RustNativeCore.ProbeAvailable = false;
        try
        {
            bool threw = false;
            try { AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(60, AiWorkloadClass.Background, null, Now); }
            catch (InvalidOperationException) { threw = true; }
            Require(threw, "unavailable runtime keeps maintenance fail-closed");
            Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
                AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal"), Now), "unavailable runtime blocks upload");
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }
        return count;
    }

    private static void CompareFallbackCases()
    {
        Compare(ManagedPolicyInterval(60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal")),
            AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal"), Now), "fallback interval");
        Compare(ManagedPolicyInterval(60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Disk latency")),
            AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(60, AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Disk latency"), Now), "fallback pressure");
        Compare(ManagedPolicyUpload(AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal")),
            AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(AiWorkloadClass.Background, Smooth(Now.AddSeconds(-1), "Normal"), Now), "fallback upload");
        Compare(ManagedPolicyUpload(AiWorkloadClass.Game, Smooth(Now.AddSeconds(-1), "Normal")),
            AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(AiWorkloadClass.Game, Smooth(Now.AddSeconds(-1), "Normal"), Now), "fallback game upload");
    }

    private static int ShortCircuits()
    {
        int count = 0;
        FieldInfo field = CacheField();
        int original = (int)field.GetValue(null)!;
        foreach (bool fallback in new[] { false, true })
        {
            SetFallback(fallback);
            AiSystemSmoothnessGuardService.ThrowOnCall = true;
            foreach (AiWorkloadClass workload in new[]
                { AiWorkloadClass.Unknown, AiWorkloadClass.Interactive, AiWorkloadClass.Game, (AiWorkloadClass)99 })
            {
                AiSystemSmoothnessGuardService.Calls = 0;
                Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
                    workload, Smooth(Now.AddSeconds(-1), "Normal"), Now), "workload upload short-circuit");
                Require(AiSystemSmoothnessGuardService.Calls == 0, "disallowed workload freshness call");
                count++;
            }
            AiSystemSmoothnessGuardService.Calls = 0;
            Compare(false, AiAutomaticWorkloadSafetyPolicy.CanUploadOwnCloudProfile(
                AiWorkloadClass.Background, null, Now), "missing smoothness upload short-circuit");
            Require(AiSystemSmoothnessGuardService.Calls == 0, "missing smoothness freshness call");
            count++;

            AiSystemSmoothnessGuardService.Calls = 0;
            Compare(180, AiAutomaticWorkloadSafetyPolicy.MaintenanceIntervalSeconds(
                60, AiWorkloadClass.Background, null, Now), "missing smoothness interval short-circuit");
            Require(AiSystemSmoothnessGuardService.Calls == 0, "missing interval freshness call");
            count++;
        }
        AiSystemSmoothnessGuardService.ThrowOnCall = false;
        field.SetValue(null, original);
        return count;
    }

    private static AiSystemSmoothnessHealth?[] SmoothnessCases() => new AiSystemSmoothnessHealth?[]
    {
        null,
        Smooth(Now.AddSeconds(-1), "Normal"),
        Smooth(Now.AddSeconds(-1), "Normal", true),
        Smooth(Now.AddSeconds(-1), "CPU pressure"),
        Smooth(Now.AddSeconds(-1), "Single-core pressure"),
        Smooth(Now.AddSeconds(-1), "Memory pressure"),
        Smooth(Now.AddSeconds(-1), "Disk pressure"),
        Smooth(Now.AddSeconds(-1), "Disk latency"),
        Smooth(Now.AddSeconds(-1), "Gaming"),
        Smooth(Now.AddSeconds(-1), "Unknown"),
        Smooth(Now.AddSeconds(-1), "Other"),
        Smooth(Now.AddSeconds(-90), "Normal"),
        Smooth(Now.AddSeconds(-91), "Normal"),
        Smooth(Now.AddSeconds(1), "Normal"),
        Smooth(default, "Normal"),
        new AiSystemSmoothnessHealth(DateTime.SpecifyKind(Now.AddSeconds(-1), DateTimeKind.Unspecified),
            0, 0, 0, "Normal", "", false)
    };

    private static AiSystemSmoothnessHealth Smooth(DateTime updated, string state, bool game = false) =>
        new(updated, 0, 0, 0, state, "", game);

    private static IEnumerable<int> States(bool present)
    {
        if (!present) { yield return -1; yield break; }
        for (int state = 0; state <= 4; state++) yield return state;
    }

    private static int ManagedPolicyInterval(int current, AiWorkloadClass workload,
        AiSystemSmoothnessHealth? smooth)
    {
        int seconds = ManagedFloor(Math.Clamp(current, 45, 240), workload);
        bool fresh = smooth is not null && ManagedFresh(smooth.UpdatedUtc, Now, FreshLimit);
        int state = smooth is null ? -1 : ManagedState(smooth.State);
        return ManagedInterval(seconds, smooth is not null, fresh, state);
    }

    private static bool ManagedPolicyUpload(AiWorkloadClass workload,
        AiSystemSmoothnessHealth? smooth) =>
        ManagedBackground(workload) && smooth is not null &&
        ManagedFresh(smooth.UpdatedUtc, Now, FreshLimit) &&
        smooth.State == "Normal" && !smooth.GameActive;

    private static int ManagedInterval(int seconds, bool present, bool fresh, int state)
    {
        seconds = Math.Clamp(seconds, 45, 240);
        if (!fresh) return Math.Max(seconds, 180);
        return state switch
        {
            2 => Math.Max(seconds, 240),
            3 or 4 => Math.Max(seconds, 180),
            _ => seconds
        };
    }

    private static int ManagedFloor(int seconds, AiWorkloadClass workload) => workload switch
    {
        AiWorkloadClass.Game => Math.Max(seconds, 180),
        AiWorkloadClass.Interactive => Math.Max(seconds, 120),
        AiWorkloadClass.Background => Math.Max(seconds, 60),
        AiWorkloadClass.Unknown => Math.Max(seconds, 120),
        _ => seconds
    };

    private static bool ManagedBackground(AiWorkloadClass workload) =>
        workload is AiWorkloadClass.Idle or AiWorkloadClass.Background;

    private static bool ManagedFresh(DateTime updated, DateTime now, TimeSpan limit) =>
        updated.Kind == DateTimeKind.Utc && now.Kind == DateTimeKind.Utc &&
        updated != default && limit >= TimeSpan.Zero && now >= updated && now - updated <= limit;

    private static int ManagedState(string state) => state switch
    {
        "Normal" => 1,
        "CPU pressure" or "Single-core pressure" or "Memory pressure" or "Disk pressure" or "Disk latency" => 2,
        "Gaming" => 3,
        "Unknown" => 4,
        _ => 0
    };

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_aiAutomaticWorkloadSafetyAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetFallback(bool fallback)
    {
        FieldInfo field = CacheField();
        field.SetValue(null, fallback ? 0 : (RustNativeCore.ProbeVersion >= RustNativeCore.AiAutomaticWorkloadSafetyAbi ? 1 : -1));
        RustNativeCore.ProbeAvailable = true;
    }

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Automatic workload mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException($"Automatic workload raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AiAutomaticWorkloadSafetyProbe]::Run()
