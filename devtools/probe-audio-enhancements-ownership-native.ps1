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
        internal static int ProbeVersion = 0x000D5800;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = (@(
    'src\SpankyhoOptimizer\Services\AudioEnhancementsOwnershipPolicy.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.AudioEnhancementsOwnership.cs'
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

public static class AudioEnhancementsOwnershipProbe
{
    private static int _comparisons;
    private static readonly int[] Values = { int.MinValue, -1, 0, 1, 2, int.MaxValue };
    private static readonly bool[] Flags = { false, true };

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_audio_owned_decision", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_decision(int operation, byte a, int b, byte c, int d, byte e);

    public static string Run()
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.AudioEnhancementsOwnershipAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;
        SetCache(-1);
        RustNativeCore.ProbeAvailable = true;

        int wrapperScenarios = WrapperScenarios();
        int policyScenarios = PolicyScenarios(false) + PolicyScenarios(true);
        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        SetCache(-1);
        RustNativeCore.ProbeVersion = abi;
        RustNativeCore.ProbeAvailable = true;
        return FormattableString.Invariant($"AUDIO_ENHANCEMENTS_OWNERSHIP_NATIVE_OK abi=0x{abi:X8} wrapperScenarios={wrapperScenarios} policyScenarios={policyScenarios} comparisons={_comparisons} diffs=0 boundary={Values.Length} rawGuards={rawGuards} fallbacks={fallbacks}");
    }

    private static int WrapperScenarios()
    {
        int scenarios = 0;
        foreach (bool recorded in Flags)
        foreach (bool exists in Flags)
        foreach (int value in Values)
        {
            bool expected = AudioEnhancementsOwnershipPolicy.ManagedNeedsNewEndpointSnapshot(recorded, exists, value);
            Require(RustNativeCore.TryAudioNeedsNewEndpointSnapshot(recorded, exists, value, out bool actual), $"needs snapshot wrapper fell back: recorded={recorded} exists={exists} value={value} cache={GetCache()} available={RustNativeCore.IsAvailable} version=0x{RustNativeCore.Version:X8} raw={raw_decision(0, (byte)(recorded ? 1 : 0), 0, (byte)(exists ? 1 : 0), value, 0)}");
            Compare(expected, actual, $"needs recorded={recorded} exists={exists} value={value}");
            scenarios++;
        }

        foreach (bool originalExists in Flags)
        foreach (int originalValue in Values)
        foreach (bool currentExists in Flags)
        foreach (int currentValue in Values)
        {
            var expected = AudioEnhancementsOwnershipPolicy.ManagedSelectApply(originalExists, originalValue, currentExists, currentValue);
            Require(RustNativeCore.TryAudioSelectApply(originalExists, originalValue, currentExists, currentValue, out var actual), "apply wrapper fell back");
            Compare(expected, actual, $"apply originalExists={originalExists} original={originalValue} currentExists={currentExists} current={currentValue}");
            scenarios++;

            var expectedNew = AudioEnhancementsOwnershipPolicy.ManagedSelectApplyForNewCapture(originalExists, originalValue, currentExists, currentValue);
            Require(RustNativeCore.TryAudioSelectApplyForNewCapture(originalExists, originalValue, currentExists, currentValue, out var actualNew), "new capture wrapper fell back");
            Compare(expectedNew, actualNew, $"new originalExists={originalExists} original={originalValue} currentExists={currentExists} current={currentValue}");
            scenarios++;
        }

        foreach (bool exists in Flags)
        foreach (bool dword in Flags)
        foreach (int value in Values)
        {
            var expected = AudioEnhancementsOwnershipPolicy.ManagedSelectRestore(exists, dword, value);
            Require(RustNativeCore.TryAudioSelectRestore(exists, dword, value, out var actual), "restore wrapper fell back");
            Compare(expected, actual, $"restore exists={exists} dword={dword} value={value}");
            scenarios++;
        }
        return scenarios;
    }

    private static int PolicyScenarios(bool fallback)
    {
        SetCache(fallback ? 0 : -1);
        int scenarios = 0;
        foreach (bool recorded in Flags)
        foreach (bool exists in Flags)
        foreach (int value in Values)
        {
            Compare(
                AudioEnhancementsOwnershipPolicy.ManagedNeedsNewEndpointSnapshot(recorded, exists, value),
                AudioEnhancementsOwnershipPolicy.NeedsNewEndpointSnapshot(recorded, exists, value),
                $"policy needs fallback={fallback}");
            scenarios++;
        }

        foreach (bool originalExists in Flags)
        foreach (int originalValue in Values)
        foreach (bool currentExists in Flags)
        foreach (int currentValue in Values)
        {
            Compare(
                AudioEnhancementsOwnershipPolicy.ManagedSelectApply(originalExists, originalValue, currentExists, currentValue),
                AudioEnhancementsOwnershipPolicy.SelectApply(originalExists, originalValue, currentExists, currentValue),
                $"policy apply fallback={fallback}");
            scenarios++;
            Compare(
                AudioEnhancementsOwnershipPolicy.ManagedSelectApplyForNewCapture(originalExists, originalValue, currentExists, currentValue),
                AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(originalExists, originalValue, currentExists, currentValue),
                $"policy new fallback={fallback}");
            scenarios++;
        }

        foreach (bool exists in Flags)
        foreach (bool dword in Flags)
        foreach (int value in Values)
        {
            Compare(
                AudioEnhancementsOwnershipPolicy.ManagedSelectRestore(exists, dword, value),
                AudioEnhancementsOwnershipPolicy.SelectRestore(exists, dword, value),
                $"policy restore fallback={fallback}");
            scenarios++;
        }
        return scenarios;
    }

    private static int RawGuards()
    {
        int guards = 0;
        foreach ((int operation, byte a, int b, byte c, int d, byte e) in new[]
        {
            (99, (byte)0, 0, (byte)0, 0, (byte)0),
            (0, (byte)2, 0, (byte)0, 0, (byte)0),
            (0, (byte)0, 0, (byte)2, 0, (byte)0),
            (0, (byte)0, 1, (byte)0, 0, (byte)0),
            (0, (byte)0, 0, (byte)0, 0, (byte)1),
            (1, (byte)2, 0, (byte)0, 0, (byte)0),
            (1, (byte)0, 0, (byte)2, 0, (byte)0),
            (1, (byte)0, 0, (byte)0, 0, (byte)1),
            (2, (byte)2, 0, (byte)0, 0, (byte)0),
            (2, (byte)0, 0, (byte)2, 0, (byte)0),
            (2, (byte)0, 0, (byte)0, 0, (byte)1),
            (3, (byte)2, 0, (byte)0, 0, (byte)0),
            (3, (byte)0, 0, (byte)0, 0, (byte)2),
            (3, (byte)0, 1, (byte)0, 0, (byte)0),
            (3, (byte)0, 0, (byte)1, 0, (byte)0),
        })
        {
            Require(raw_decision(operation, a, b, c, d, e) == -1, $"raw operation={operation} a={a} b={b} c={c} e={e}");
            guards++;
        }
        return guards;
    }

    private static int Fallbacks(int abi)
    {
        int fallbacks = 0;
        RustNativeCore.ProbeVersion = abi - 0x100;
        SetCache(-1);
        Compare(
            AudioEnhancementsOwnershipPolicy.ManagedSelectApply(true, 0, true, 1),
            AudioEnhancementsOwnershipPolicy.SelectApply(true, 0, true, 1),
            "old ABI fallback");
        fallbacks++;

        RustNativeCore.ProbeVersion = abi;
        RustNativeCore.ProbeAvailable = false;
        SetCache(-1);
        Compare(
            AudioEnhancementsOwnershipPolicy.ManagedSelectRestore(true, true, 1),
            AudioEnhancementsOwnershipPolicy.SelectRestore(true, true, 1),
            "unavailable library fallback");
        fallbacks++;

        RustNativeCore.ProbeAvailable = true;
        SetCache(0);
        Compare(
            AudioEnhancementsOwnershipPolicy.ManagedNeedsNewEndpointSnapshot(false, true, 1),
            AudioEnhancementsOwnershipPolicy.NeedsNewEndpointSnapshot(false, true, 1),
            "disabled export cache fallback");
        fallbacks++;
        return fallbacks;
    }

    private static FieldInfo CacheField() => typeof(RustNativeCore).GetField(
        "_audioEnhancementsOwnershipAbi", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static int GetCache() => (int)CacheField().GetValue(null)!;
    private static void SetCache(int value) => CacheField().SetValue(null, value);

    private static void Compare<T>(T expected, T actual, string label)
    {
        _comparisons++;
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"Audio ownership mismatch at comparison {_comparisons} ({label}): managed=[{expected}], native=[{actual}].");
    }

    private static void Require(bool condition, string label)
    {
        if (!condition)
            throw new InvalidOperationException($"Audio ownership raw guard failed: {label}.");
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[AudioEnhancementsOwnershipProbe]::Run()
