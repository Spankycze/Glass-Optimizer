using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record TweakPreflightIssue(string TweakId, string Name, string Severity, string Message);
public sealed record TweakPreflightReport(bool CanApply, IReadOnlyList<TweakPreflightIssue> Issues);

public static partial class TweakPreflightService
{
    private static readonly Lazy<bool> Administrator = new(WorkerPrivilegePolicy.IsAdministrator, true);

    public static void Warm()
    {
        var sw = Stopwatch.StartNew();
        _ = Administrator.Value;
        var capabilities = WindowsCapabilityService.Current;
        var sample = CatalogService.GetTweaks("system").Take(12).ToArray();
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var tweak in sample)
            map.TryAdd(tweak.Id, tweak);
        foreach (var tweak in sample)
        {
            _ = TweakVersionMatrixService.Check(tweak);
            _ = TweakCompatibilityService.CheckStatic(tweak, capabilities);
        }
        _ = TweakDependencyRulesService.Evaluate(map).ToArray();
        LogService.Info("performance", $"PREFLIGHT_WARM totalMs={sw.ElapsedMilliseconds} sample={sample.Length}");
    }

    // Synchronous, read-only fail-closed gate. The mutation engine calls it
    // BEFORE starting even backup I/O; full compatibility checks still run
    // alongside backup capture for already-valid batches.
    internal static IReadOnlyList<TweakPreflightIssue> FindBatchConflicts(
        IReadOnlyList<TweakDefinition> dirty, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryFindBatchConflictsNative(dirty, token, out var nativeIssues))
            return nativeIssues;

        var issues = new List<TweakPreflightIssue>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (tweak is null || string.IsNullOrWhiteSpace(tweak.Id))
            {
                issues.Add(new("", "Neplatný tweak", "Block",
                    "Prázdná identita tweaku; dávka nebyla spuštěna."));
                continue;
            }
            if (!ids.Add(tweak.Id))
                issues.Add(new(tweak.Id, tweak.Name, "Block",
                    "Duplicitní identita tweaku v dávce; před použitím zkontroluj výběr."));
        }
        if (issues.Any(x => x.Severity == "Block"))
            return issues;

        var registryTargets = new Dictionary<string, TweakDefinition>(
            StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (tweak.RegistryHive is not { } hive ||
                string.IsNullOrWhiteSpace(tweak.RegistryPath) ||
                string.IsNullOrWhiteSpace(tweak.RegistryValueName))
                continue;
            string target = $"{(int)hive}|{tweak.RegistryPath.TrimEnd('\\')}|{tweak.RegistryValueName}";
            if (!registryTargets.TryAdd(target, tweak))
            {
                TweakDefinition previous = registryTargets[target];
                // Even identically enabled registry definitions can have
                // different disabled/original-value behavior. One physical
                // registry value must have only one owner in an apply batch;
                // a warning would still allow duplicate native writes.
                issues.Add(new(tweak.Id, tweak.Name, "Block",
                    $"Duplicitní cíl registru jako {previous.Id}; změny zablokovány."));
            }
        }
        return issues;
    }

    private static bool TryFindBatchConflictsNative(
        IReadOnlyList<TweakDefinition> dirty,
        CancellationToken token,
        out List<TweakPreflightIssue> issues)
    {
        return TryFindBatchConflictsNativePhase(dirty, token, out issues);
    }

    private static bool ContainsControlDelimiter(string value) =>
        value.IndexOfAny(['\t', '\r', '\n', '\x1F']) >= 0;


}
