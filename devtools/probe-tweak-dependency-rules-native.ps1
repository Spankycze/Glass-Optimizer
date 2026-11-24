param(
    [string]$NativePath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll',
    [int]$Rounds = 100000,
    [int]$Repeats = 5
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$nativePath = [IO.Path]::GetFullPath($NativePath)
if (-not (Test-Path -LiteralPath $nativePath -PathType Leaf)) { throw "Native DLL missing: $nativePath" }

$stub = @'
namespace SpankyhoOptimizer.Models
{
    public sealed record TweakDefinition(bool Pending);
}

namespace SpankyhoOptimizer.Services
{
    public sealed record TweakPreflightIssue(string TweakId, string Name, string Severity, string Message);

    public static partial class RustNativeCore
    {
        internal const string DllName = @"__NATIVE_PATH__";
        internal static bool ProbeAvailable = true;
        internal static int ProbeVersion = 0x000D5000;
        private static bool? _available = true;
        internal static bool IsAvailable => ProbeAvailable && _available == true;
        internal static int Version => ProbeVersion;
    }
}
'@
$stub = $stub.Replace('__NATIVE_PATH__', $nativePath.Replace('"', '""'))
$sources = ($sourcePaths = @(
    'src\SpankyhoOptimizer\Services\TweakDependencyRulesService.cs',
    'src\SpankyhoOptimizer\Services\RustNativeCore.TweakDependencyRules.cs'
) | ForEach-Object {
    $text = Get-Content -LiteralPath (Join-Path $root $_) -Raw
    $text = $text -replace '(?m)^using [^\r\n]+;\r?\n', ''
    $text = $text -replace 'namespace SpankyhoOptimizer.Services;', "namespace SpankyhoOptimizer.Services`n{"
    $text + "`n}`n"
}) -join "`n"

$harness = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

public static class TweakDependencyRulesProbe
{
    private static readonly string[] Ids =
    {
        "net.rssglobal", "net.rss", "sys.vbs", "sys.hvci", "sys.hypervisor"
    };
    private static int _comparisons;
    private static int _sink;

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_native_version", CallingConvention = CallingConvention.Cdecl)]
    private static extern int probe_native_version();

    [DllImport(RustNativeCore.DllName, EntryPoint = "spanky_tweak_dependency_issue_mask", CallingConvention = CallingConvention.Cdecl)]
    private static extern int raw_issue_mask(ushort state);

    public static string Run(int rounds, int repeats)
    {
        int abi = probe_native_version();
        if (abi < RustNativeCore.TweakDependencyRulesAbi)
            throw new InvalidOperationException($"Native ABI too old: 0x{abi:X8}.");
        RustNativeCore.ProbeVersion = abi;

        int boundary = Boundaries();
        int scenarios = 0;
        foreach (bool ignoreCase in new[] { false, true })
        {
            for (int state = 0; state <= 0x03ff; state++)
            {
                int present = state & 0x1f;
                int pending = (state >> 5) & 0x1f;
                if ((pending & ~present) != 0)
                    continue;
                Check(BuildDirty((ushort)state, ignoreCase));
                scenarios++;
            }
        }

        int rawGuards = RawGuards();
        int fallbacks = Fallbacks(abi);
        var managedSamples = new List<(double Ms, long Bytes)>();
        var nativeSamples = new List<(double Ms, long Bytes)>();
        for (int repeat = 0; repeat < repeats; repeat++)
        {
            managedSamples.Add(Measure(rounds, false));
            nativeSamples.Add(Measure(rounds, true));
        }
        double managedMs = Median(managedSamples.Select(x => x.Ms));
        double nativeMs = Median(nativeSamples.Select(x => x.Ms));
        long managedBytes = (long)Median(managedSamples.Select(x => (double)x.Bytes));
        long nativeBytes = (long)Median(nativeSamples.Select(x => (double)x.Bytes));
        return FormattableString.Invariant($"TWEAK_DEPENDENCY_RULES_NATIVE_OK abi=0x{abi:X8} scenarios={scenarios} comparisons={_comparisons} diffs=0 boundary={boundary} rawGuards={rawGuards} fallbacks={fallbacks} managedMedianMs={managedMs:F3} nativeMedianMs={nativeMs:F3} ratio={nativeMs / managedMs:F2} managedAllocB={managedBytes} nativeAllocB={nativeBytes} sink={_sink}");
    }

    private static int Boundaries()
    {
        int count = 0;
        void State(ushort state, bool ignoreCase = false)
        {
            Check(BuildDirty(state, ignoreCase));
            count++;
        }

        State(0x0000);
        State(0x03ff);
        State(0x0061);
        State(0x0062);
        State(0x00e4);
        State(0x00a4);
        State(0x0094);
        State(0x008c);
        State(0x002c);
        State(0x03ff, true);
        State(0x00b7);

        var unrelated = new Dictionary<string, TweakDefinition>(StringComparer.Ordinal)
        {
            ["other"] = new(true)
        };
        Check(unrelated);
        count++;

        var lazy = new Dictionary<string, TweakDefinition>(StringComparer.Ordinal);
        var native = TweakDependencyRulesService.Evaluate(lazy);
        var managed = TweakDependencyRulesService.ManagedEvaluate(lazy);
        lazy["sys.vbs"] = new(true);
        Compare(managed.ToArray(), native.ToArray());
        count++;
        return count;
    }

    private static int RawGuards()
    {
        int count = 0;
        if (raw_issue_mask(0x0400) != -1)
            throw new InvalidOperationException("Unknown state bit accepted."); count++;
        if (raw_issue_mask(0x0020) != -1)
            throw new InvalidOperationException("Pending bit without presence accepted."); count++;
        if (raw_issue_mask(0xffff) != -1)
            throw new InvalidOperationException("Invalid full state accepted."); count++;
        if (raw_issue_mask(0x0000) != 0)
            throw new InvalidOperationException("Empty state produced an issue."); count++;
        if (raw_issue_mask(0x03ff) != 0)
            throw new InvalidOperationException("Fully pending state produced an issue."); count++;
        return count;
    }

    private static int Fallbacks(int abi)
    {
        int count = 0;
        var dirty = BuildDirty(0x00b7, false);
        RustNativeCore.ProbeAvailable = false;
        try
        {
            if (TweakDependencyRulesService.Evaluate(dirty).Count() != 3)
                throw new InvalidOperationException("Unavailable-core fallback failed.");
            count++;
        }
        finally { RustNativeCore.ProbeAvailable = true; }

        FieldInfo field = typeof(RustNativeCore).GetField("_tweakDependencyRulesAbi",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        int original = (int)field.GetValue(null)!;
        field.SetValue(null, -1);
        RustNativeCore.ProbeVersion = abi - 1;
        try
        {
            if (TweakDependencyRulesService.Evaluate(dirty).Count() != 3)
                throw new InvalidOperationException("Old-ABI fallback failed.");
            count++;
        }
        finally
        {
            RustNativeCore.ProbeVersion = abi;
            field.SetValue(null, original);
        }

        field.SetValue(null, 0);
        try
        {
            PropertyInfo available = typeof(RustNativeCore).GetProperty("TweakDependencyRulesAvailable",
                BindingFlags.Static | BindingFlags.NonPublic)!;
            if ((bool)available.GetValue(null)! || TweakDependencyRulesService.Evaluate(dirty).Count() != 3)
                throw new InvalidOperationException("Disabled-feature fallback failed.");
            count++;
        }
        finally { field.SetValue(null, original); }
        return count;
    }

    private static IReadOnlyDictionary<string, TweakDefinition> BuildDirty(ushort state, bool ignoreCase)
    {
        var dirty = new Dictionary<string, TweakDefinition>(
            ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        for (int index = 0; index < Ids.Length; index++)
        {
            if ((state & (1 << index)) == 0)
                continue;
            string id = ignoreCase ? Ids[index].ToUpperInvariant() : Ids[index];
            dirty[id] = new((state & (1 << (index + 5))) != 0);
        }
        dirty["other"] = new(true);
        return dirty;
    }

    private static void Check(IReadOnlyDictionary<string, TweakDefinition> dirty)
    {
        var expected = WithManaged(() => TweakDependencyRulesService.ManagedEvaluate(dirty).ToArray());
        var actual = WithNative(() => TweakDependencyRulesService.Evaluate(dirty).ToArray());
        _comparisons++;
        Compare(expected, actual);
    }

    private static void Compare(TweakPreflightIssue[] expected, TweakPreflightIssue[] actual)
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"Dependency rule mismatch at comparison {_comparisons}: managed=[{string.Join("|", expected)}], native=[{string.Join("|", actual)}].");
    }

    private static T WithManaged<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = false;
        try { return policy(); }
        finally { RustNativeCore.ProbeAvailable = true; }
    }

    private static T WithNative<T>(Func<T> policy)
    {
        RustNativeCore.ProbeAvailable = true;
        return policy();
    }

    private static (double Ms, long Bytes) Measure(int rounds, bool native)
    {
        var dirty = BuildDirty(0x00b7, false);
        RustNativeCore.ProbeAvailable = native;
        Func<TweakPreflightIssue[]> policy = native
            ? () => TweakDependencyRulesService.Evaluate(dirty).ToArray()
            : () => TweakDependencyRulesService.ManagedEvaluate(dirty).ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++)
            _sink ^= policy().Length;
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(x => x).ToArray();
        int middle = sorted.Length / 2;
        return (sorted.Length & 1) == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
'@

$combined = $stub + "`n" + $sources + "`n" + $harness
$usingLines = [regex]::Matches($combined, '(?m)^using [^;]+;\r?$') |
    ForEach-Object { $_.Value.TrimEnd("`r") } | Sort-Object -Unique
$combined = [regex]::Replace($combined, '(?m)^using [^;]+;\r?\n', '')
Add-Type -TypeDefinition ("#nullable enable`n" + ($usingLines -join "`n") + "`n" + $combined) -Language CSharp
[TweakDependencyRulesProbe]::Run($Rounds, $Repeats)
