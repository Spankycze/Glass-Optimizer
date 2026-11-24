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
        internal static int ProbeVersion = 0x000D5900;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }

    public sealed record AdaptivePowerRuntimeStatus(
        DateTime UpdatedUtc,
        long ForegroundWindowHandle,
        int ForegroundProcessId);

    public sealed class AiSystemRuntimeConfig;
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\LatestOnlyAsyncWorkLane.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.FanAiTickEvidence.cs'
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
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

public static class FanAiTickEvidenceProbe
{
    private const long FourSecondsTicks = 40_000_000;
    private static int _comparisons;
    private static readonly long[] Handles = { 0, 1, -1, long.MinValue, long.MaxValue };
    private static readonly int[] ProcessIds = { int.MinValue, -1, 0, 1, int.MaxValue };
    private static readonly bool[] Flags = { false, true };

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_fan_ai_tick_evidence", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_evidence(
        long capturedTicks, long statusUpdatedTicks, long nowTicks,
        byte statusPresent, byte cpuEvidenceAvailable,
        long statusWindowHandle, int statusProcessId,
        long liveWindowHandle, int liveProcessId);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.FanAiTickEvidenceAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        RustNativeCore.ProbeAvailable = true;

        int scenarios = Scenarios(abi);
        int kinds = DateTimeKinds();
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        SetCache(-1);
        RustNativeCore.ProbeVersion = abi;
        RustNativeCore.ProbeAvailable = true;
        return FormattableString.Invariant($"FAN_AI_TICK_EVIDENCE_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} kindScenarios={kinds} comparisons={_comparisons} diffs=0 rawGuards={rawGuards} fallbacks={fallbacks}");
    }

    private static int Scenarios(int abi)
    {
        const long nowTicks = 638_968_832_000_000_000;
        long[] deltas = {
            -nowTicks, -FourSecondsTicks - 1, -FourSecondsTicks, -1,
            0, 1, FourSecondsTicks, FourSecondsTicks + 1, DateTime.MaxValue.Ticks - nowTicks
        };
        var now = new DateTime(nowTicks, DateTimeKind.Utc);
        int scenarios = 0;
        foreach (long capturedDelta in deltas)
        foreach (long statusDelta in deltas)
        foreach (bool statusPresent in Flags)
        foreach (bool cpuAvailable in Flags)
        foreach (long statusHandle in Handles)
        foreach (long liveHandle in Handles)
        foreach (int statusPid in ProcessIds)
        foreach (int livePid in ProcessIds)
        {
            var captured = new DateTime(nowTicks + capturedDelta, DateTimeKind.Utc);
            var updated = new DateTime(nowTicks + statusDelta, DateTimeKind.Utc);
            var status = statusPresent
                ? new AdaptivePowerRuntimeStatus(updated, statusHandle, statusPid)
                : null;
            var observation = new FanAiTickObservation(captured, false, 0, cpuAvailable, status, null);
            bool expected = FanAiTickObservation.ManagedCanUseEvidence(observation, now, ((nint)liveHandle, livePid));
            Require(RustNativeCore.TryFanAiTickObservationEvidence(
                captured, statusPresent, statusPresent ? updated : default, now,
                cpuAvailable, statusPresent ? statusHandle : 0, statusPresent ? statusPid : 0,
                (nint)liveHandle, livePid, out bool actual),
                $"wrapper fell back at scenario {scenarios + 1} abi=0x{abi:X8}");
            Compare(expected, actual, $"wrapper scenario={scenarios + 1} captured={captured.Ticks} updated={updated.Ticks} now={now.Ticks} present={statusPresent} cpu={cpuAvailable} statusHandle={statusHandle} liveHandle={liveHandle} statusPid={statusPid} livePid={livePid}");
            Compare(expected, observation.CanUseEvidence(now, ((nint)liveHandle, livePid)), $"policy scenario={scenarios + 1}");
            scenarios++;
        }
        return scenarios;
    }

    private static int DateTimeKinds()
    {
        DateTimeKind[] kinds = { DateTimeKind.Unspecified, DateTimeKind.Utc, DateTimeKind.Local };
        long[] tickValues = { DateTime.MinValue.Ticks, 0, 1, 638_968_832_000_000_000, DateTime.MaxValue.Ticks };
        int scenarios = 0;
        foreach (long capturedTicks in tickValues)
        foreach (long updatedTicks in tickValues)
        foreach (long nowTicks in tickValues)
        foreach (DateTimeKind capturedKind in kinds)
        foreach (DateTimeKind updatedKind in kinds)
        foreach (DateTimeKind nowKind in kinds)
        {
            var captured = new DateTime(capturedTicks, capturedKind);
            var updated = new DateTime(updatedTicks, updatedKind);
            var now = new DateTime(nowTicks, nowKind);
            var observation = new FanAiTickObservation(
                captured, true, 1, true,
                new AdaptivePowerRuntimeStatus(updated, 42, 7), null);
            Compare(
                FanAiTickObservation.ManagedCanUseEvidence(observation, now, (42, 7)),
                observation.CanUseEvidence(now, (42, 7)),
                $"kinds captured={capturedKind} updated={updatedKind} now={nowKind}");
            scenarios++;
        }
        return scenarios;
    }

    private static int RawGuards()
    {
        int guards = 0;
        foreach ((long captured, long updated, long now, byte present, byte cpu) in new (long, long, long, byte, byte)[]
        {
            (0, 0, 0, (byte)2, (byte)0),
            (0, 0, 0, (byte)0, (byte)2),
            (-1, 0, 0, (byte)0, (byte)0),
            (long.MinValue, 0, 0, (byte)0, (byte)0),
            (0, 0, -1, (byte)0, (byte)0),
            (0, 0, long.MinValue, (byte)0, (byte)0),
            (0, -1, 0, (byte)1, (byte)1),
            (0, long.MinValue, 0, (byte)1, (byte)1),
            (0, 1, 0, (byte)0, (byte)0),
            (0, 0, 0, (byte)0, (byte)0),
            (0, 0, 0, (byte)0, (byte)0),
        })
        {
            long handle = guards >= 9 ? 1 : 0;
            int pid = guards >= 10 ? 1 : 0;
            Require(raw_evidence(captured, updated, now, present, cpu, handle, pid, 0, 0) == -1,
                $"guard={guards + 1}");
            guards++;
        }
        return guards;
    }

    private static int Fallbacks(int abi)
    {
        var observation = new FanAiTickObservation(
            new DateTime(638_968_832_000_000_000, DateTimeKind.Utc), true, 1, true,
            new AdaptivePowerRuntimeStatus(new DateTime(638_968_832_000_000_000, DateTimeKind.Utc), 42, 7), null);
        var now = new DateTime(638_968_832_000_000_000, DateTimeKind.Utc);
        int fallbacks = 0;

        RustNativeCore.ProbeVersion = abi - 0x100;
        SetCache(-1);
        CompareFallback("old ABI", observation, now);
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        RustNativeCore.ProbeAvailable = false;
        SetCache(-1);
        CompareFallback("unavailable library", observation, now);
        fallbacks++;

        RustNativeCore.ProbeAvailable = true;
        SetCache(0);
        CompareFallback("disabled export cache", observation, now);
        fallbacks++;
        return fallbacks;
    }

    private static void CompareFallback(string label, FanAiTickObservation observation, DateTime now)
    {
        Compare(
            FanAiTickObservation.ManagedCanUseEvidence(observation, now, (42, 7)),
            observation.CanUseEvidence(now, (42, 7)), label);
    }

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_fanAiTickEvidenceAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void SetCache(int value) => CacheField().SetValue(null, value);

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Fan evidence mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Fan evidence raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[FanAiTickEvidenceProbe]::Run()
