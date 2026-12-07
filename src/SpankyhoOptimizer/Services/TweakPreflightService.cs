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

public static class TweakPreflightService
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
        issues = new List<TweakPreflightIssue>();
        if (dirty.Count == 0)
            return true;

        var sb = new StringBuilder(dirty.Count * 64);
        for (int i = 0; i < dirty.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition? tweak = dirty[i];
            string id = tweak?.Id ?? string.Empty;
            string hive = tweak?.RegistryHive is { } h
                ? ((int)h).ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            string regPath = tweak?.RegistryPath ?? string.Empty;
            string regValue = tweak?.RegistryValueName ?? string.Empty;
            if (ContainsControlDelimiter(id) || ContainsControlDelimiter(regPath) || ContainsControlDelimiter(regValue))
                return false;
            sb.Append(id).Append('\t').Append(hive).Append('\t')
                .Append(regPath).Append('\t').Append(regValue).Append('\n');
        }

        if (!RustNativeCore.TryFindTweakBatchConflicts(sb.ToString(), out string output))
            return false;

        if (output.Length == 0)
            return true;

        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ||
                idx < 0 || idx >= dirty.Count)
                return false;

            TweakDefinition? tweak = dirty[idx];
            switch (parts[0])
            {
                case "E":
                    issues.Add(new("", "Neplatný tweak", "Block",
                        "Prázdná identita tweaku; dávka nebyla spuštěna."));
                    break;
                case "D":
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak", "Block",
                        "Duplicitní identita tweaku v dávce; před použitím zkontroluj výběr."));
                    break;
                case "R":
                    if (parts.Length < 3 ||
                        !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ownerIdx) ||
                        ownerIdx < 0 || ownerIdx >= dirty.Count)
                        return false;
                    TweakDefinition? previous = dirty[ownerIdx];
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak", "Block",
                        $"Duplicitní cíl registru jako {previous?.Id ?? ""}; změny zablokovány."));
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    private static bool ContainsControlDelimiter(string value) =>
        value.IndexOfAny(['\t', '\r', '\n', '\x1F']) >= 0;

    // Cheap, read-only admission for known unsupported Windows builds and
    // capabilities. Run before backup persistence; full hardware-dependent
    // validation still runs asynchronously after this early gate.
    internal static IReadOnlyList<TweakPreflightIssue> FindStaticCompatibilityBlocks(
        IReadOnlyList<TweakDefinition> dirty, CancellationToken token)
    {
        var issues = new List<TweakPreflightIssue>();
        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            var version = TweakVersionMatrixService.Check(tweak);
            if (!version.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", version.Message));
        }
        // A known unsupported Windows build needs neither expensive capability
        // discovery nor backup I/O. Reject it before probing the host.
        if (issues.Count != 0) return issues;

        var capabilities = WindowsCapabilityService.Current;
        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            var compatibility = TweakCompatibilityService.CheckStatic(tweak, capabilities);
            if (!compatibility.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", compatibility.Reason));
        }
        return issues;
    }

    // Validate selection-only dependencies before backup persistence or
    // hardware enumeration. The full preflight still independently validates
    // compatibility and reports non-blocking relationship warnings.
    internal static IReadOnlyList<TweakPreflightIssue> FindDependencyBlocks(
        IReadOnlyList<TweakDefinition> dirty, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryFindDependencyBlocksNative(dirty, token, out var nativeIssues))
            return nativeIssues;

        var issues = new List<TweakPreflightIssue>();
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (tweak is null || string.IsNullOrWhiteSpace(tweak.Id) ||
                !map.TryAdd(tweak.Id, tweak))
            {
                issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                    "Block", "Neplatná nebo duplicitní identita v dávce."));
            }
        }
        if (issues.Count != 0) return issues;

        foreach (TweakDefinition tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (!tweak.Pending) continue;

            foreach (string required in tweak.RequiresTweaks)
            {
                if (!map.TryGetValue(required, out var dependency) || !dependency.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block",
                        $"Vyžaduje aktivní tweak {required}."));
            }
            foreach (string conflict in tweak.ConflictsWithTweaks)
            {
                if (map.TryGetValue(conflict, out var other) && other.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block",
                        $"Konflikt s tweakem {conflict}."));
            }
        }

        issues.AddRange(TweakDependencyRulesService.Evaluate(map)
            .Where(issue => issue.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)));
        return issues;
    }

    private static bool TryFindDependencyBlocksNative(
        IReadOnlyList<TweakDefinition> dirty,
        CancellationToken token,
        out List<TweakPreflightIssue> issues)
    {
        issues = new List<TweakPreflightIssue>();
        if (dirty.Count == 0)
            return true;

        var sb = new StringBuilder(dirty.Count * 64);
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase);
        bool allUniqueValid = true;
        for (int i = 0; i < dirty.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition? tweak = dirty[i];
            string id = tweak?.Id ?? string.Empty;
            if (ContainsControlDelimiter(id))
                return false;
            if (tweak is null || string.IsNullOrWhiteSpace(id) || !map.TryAdd(id, tweak))
                allUniqueValid = false;

            sb.Append(id).Append('\t').Append(tweak?.Pending == true ? '1' : '0').Append('\t');
            if (tweak?.RequiresTweaks is { Length: > 0 } reqs)
            {
                for (int r = 0; r < reqs.Length; r++)
                {
                    if (ContainsControlDelimiter(reqs[r])) return false;
                    if (r > 0) sb.Append('\x1F');
                    sb.Append(reqs[r]);
                }
            }
            sb.Append('\t');
            if (tweak?.ConflictsWithTweaks is { Length: > 0 } confs)
            {
                for (int c = 0; c < confs.Length; c++)
                {
                    if (ContainsControlDelimiter(confs[c])) return false;
                    if (c > 0) sb.Append('\x1F');
                    sb.Append(confs[c]);
                }
            }
            sb.Append('\n');
        }

        if (!RustNativeCore.TryFindTweakDependencyBlocks(sb.ToString(), out string output))
            return false;

        bool hadIdError = false;
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length < 2 ||
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ||
                idx < 0 || idx >= dirty.Count)
                return false;

            TweakDefinition? tweak = dirty[idx];
            switch (parts[0])
            {
                case "I":
                    hadIdError = true;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", "Neplatná nebo duplicitní identita v dávce."));
                    break;
                case "Q":
                    if (parts.Length < 3) return false;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", $"Vyžaduje aktivní tweak {parts[2]}."));
                    break;
                case "C":
                    if (parts.Length < 3) return false;
                    issues.Add(new(tweak?.Id ?? "", tweak?.Name ?? "Neplatný tweak",
                        "Block", $"Konflikt s tweakem {parts[2]}."));
                    break;
                default:
                    return false;
            }
        }

        if (hadIdError || !allUniqueValid)
            return true;

        issues.AddRange(TweakDependencyRulesService.Evaluate(map)
            .Where(issue => issue.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase)));
        return true;
    }

    public static async Task<TweakPreflightReport> ValidateAsync(TweakDefinition[] dirty, CancellationToken token)
    {
        var perf = Stopwatch.StartNew();
        var issues = new List<TweakPreflightIssue>();
        if (dirty.Length == 0) return new(true, issues);
        bool admin = Administrator.Value;
        long adminMs = perf.ElapsedMilliseconds;
        issues.AddRange(FindBatchConflicts(dirty, token));
        if (issues.Any(x => x.Severity == "Block"))
            return new(false, issues);
        var map = dirty.ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        long mapMs = perf.ElapsedMilliseconds - adminMs;
        HardwareSnapshot? hardware = null;
        if (dirty.Any(x => !string.Equals(x.HardwareScope, "Any", StringComparison.OrdinalIgnoreCase)))
            hardware = await HardwareSnapshotService.GetAsync(false, token);
        long hardwareMs = perf.ElapsedMilliseconds - adminMs - mapMs;
        long loopStart = perf.ElapsedMilliseconds;

        foreach (var tweak in dirty)
        {
            token.ThrowIfCancellationRequested();
            if (tweak.RequiresAdmin && !admin)
                issues.Add(new(tweak.Id, tweak.Name, "Warn", "Při použití změny bude vyžádáno potvrzení UAC."));
            var version = TweakVersionMatrixService.Check(tweak);
            if (!version.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", version.Message));
            else if (!version.Tested)
                issues.Add(new(tweak.Id, tweak.Name, "Warn", version.Message));
            var compatibility = TweakCompatibilityService.CheckWithSnapshot(tweak, hardware);
            if (!compatibility.Supported)
                issues.Add(new(tweak.Id, tweak.Name, "Block", compatibility.Reason));

            if (!tweak.Pending) continue;
            foreach (string required in tweak.RequiresTweaks)
            {
                if (!map.TryGetValue(required, out var dep) || !dep.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block", $"Vyžaduje aktivní tweak {required}."));
            }
            foreach (string conflict in tweak.ConflictsWithTweaks)
            {
                if (map.TryGetValue(conflict, out var other) && other.Pending)
                    issues.Add(new(tweak.Id, tweak.Name, "Block", $"Konflikt s tweakem {conflict}."));
            }
        }
        long loopMs = perf.ElapsedMilliseconds - loopStart;
        long depsStart = perf.ElapsedMilliseconds;
        issues.AddRange(TweakDependencyRulesService.Evaluate(map));
        long depsMs = perf.ElapsedMilliseconds - depsStart;
        bool canApply = issues.All(x => !x.Severity.Equals("Block", StringComparison.OrdinalIgnoreCase));
        LogService.Info("performance", $"PREFLIGHT_PHASE count={dirty.Length} adminMs={adminMs} mapMs={mapMs} hardwareMs={hardwareMs} loopMs={loopMs} depsMs={depsMs} totalMs={perf.ElapsedMilliseconds}");
        return new(canApply, issues);
    }

}
