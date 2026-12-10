using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record AiTweakRuntimeItem(string Id, string Section, bool Eligible, bool Managed, string Reason);
public sealed record AiTweakRuntimeHealth(DateTime UpdatedUtc, bool Enabled, int Total, int Eligible,
    int Managed, int Deferred, int Restored, int ManualOverrides, string LastAction, string LastError,
    AiTweakRuntimeItem[] Items, string TrialPhase = "Observation", int MeasuredCandidates = 0,
    int Accepted = 0, int Rejected = 0, string LastEvidence = "");

public static class AiTweakRuntimePolicy
{
    // A stale tick must never start a registry write after the global AI or
    // tweak scope is disabled. This does NOT prevent restoring owned writes.
    internal static bool AllowsNewTweakWrite(AiSystemRuntimeConfig config) =>
        config.Enabled && config.SelfOptimizationEnabled && config.TweaksEnabled;

    // Shared literal safety denylist, evaluated for each catalog candidate.
    // Keep original case-insensitive substring rules and decision order.
    private static readonly string[] ProtectedRegistryFragments =
    {
        @"CurrentControlSet\Services", @"DeviceGuard", @"Windows Defender",
        @"WindowsUpdate", @"PowerSchemes", @"\Winlogon", @"\Policies\System",
        @"Tcpip", @"TCPIP6", @"Control\Class", @"Control\Storage", @"NetworkCards"
    };

    // Recommended catalog policy, not a claim of measured/LLM performance improvements.
    public static string DeferredReason(TweakDefinition t)
    {
        if (t.Id.StartsWith("sec.", StringComparison.OrdinalIgnoreCase))
            return "Security hardening is managed by AI Security Guard";
        if (t.Section.Equals("defender", StringComparison.OrdinalIgnoreCase))
            return "Defender has a dedicated owner; performance AI never weakens protection";
        if (t.Risk != TweakRisk.Safe) return "Optional/advanced: manual decision";
        if (t.RestartRequired) return "Requires restart";
        if (!t.Recommended) return "Not recommended by catalog";
        if (!string.IsNullOrEmpty(t.Warning)) return "Catalog warning: manual decision";
        if (!t.RegistryHive.HasValue || t.RegistryPath == null || t.RegistryValueName == null ||
            !t.RegistryEnabledValue.HasValue || t.RevertMode != "OriginalRegistryValue" || !t.CanRestoreOriginal)
            return "Command/destructive action: exact original-value restore unavailable";
        if (t.RegistryEnabledValue < int.MinValue || t.RegistryEnabledValue > int.MaxValue)
            return "Unsupported registry value";
        if (t.RequiresTweaks.Length != 0 || t.ConflictsWithTweaks.Length != 0)
            return "Dependency/conflict: manual decision";
        if (!t.HardwareScope.Equals("Any", StringComparison.OrdinalIgnoreCase)) return "Hardware-specific: manual decision";
        if (t.Section is "defender" or "update" or "power")
            return "Security/update/device/power policy has a dedicated owner";
        string path = t.RegistryPath;
        foreach (string fragment in ProtectedRegistryFragments)
            if (path.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return "Critical or independently managed target";
        return string.Empty;
    }
}

public interface IAiTweakRuntimeBackend
{
    string DeferredReason(TweakDefinition tweak) => string.Empty;
    Task<string> CaptureAsync(TweakDefinition tweak, CancellationToken token);
    Task<bool> IsEnabledAsync(TweakDefinition tweak, CancellationToken token);
    string ExpectedSignature(TweakDefinition tweak);
    Task ApplyAsync(TweakDefinition tweak, string backupId, CancellationToken token);
    Task RestoreAsync(TweakDefinition tweak, string backupId, string original, CancellationToken token);
}

public sealed partial class AiTweakRuntimeService
{
    private sealed record Ownership(string Id, string Target, string BackupId, string Original,
        string Applied, bool Managed, bool Suppressed, bool ManualOverride, DateTime ChangedUtc, string Reason);
    private static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer", "ai-tweak-ownership.json");
    private static readonly string HealthPath = Path.Combine(Path.GetDirectoryName(DefaultPath)!, "ai-tweak-health.json");
    private static readonly SemaphoreSlim DefaultGate = new(1, 1);
    private static readonly ObservedJsonSnapshotCache<AiTweakRuntimeHealth> HealthSnapshot = new(HealthPath);
    private readonly SemaphoreSlim _gate;
    private readonly Func<IEnumerable<TweakDefinition>> _catalog;
    private readonly IAiTweakRuntimeBackend _backend;
    private readonly string _path;
    private TweakDefinition[]? _definitions;
    private readonly Dictionary<string, long> _observed = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Ownership> _owned = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxOwnershipJournalBytes = 1024 * 1024;
    private byte[]? _trustedJournalDigest;
    private bool _trustedJournalKnown;
    private static bool SameTweakId(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    // Registry hives, paths and value names are case-insensitive on Windows.
    // A casing-only catalog change must not orphan an AI-owned restoration,
    // while any real target/value change remains blocked.
    private static bool SameOwnedTarget(TweakDefinition tweak, string target) =>
        string.Equals(Target(tweak), target, StringComparison.OrdinalIgnoreCase);
    private int _cursor, _restored;
    private DateTime _cooldown;
    private string _lastAction = "Catalog policy observation", _lastError = "";
    public AiTweakRuntimeHealth Health { get; private set; } = new(DateTime.MinValue, false, 0, 0, 0, 0, 0, 0, "", "", Array.Empty<AiTweakRuntimeItem>());

    public AiTweakRuntimeService() : this(
        () => CatalogService.EnumerateTweakSources()
            .SelectMany(s => s.Factory()).GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()),
        new RegistryBackend(), DefaultPath, feedbackRequired: true) { }

    public AiTweakRuntimeService(Func<IEnumerable<TweakDefinition>> catalog, IAiTweakRuntimeBackend backend, string ownershipPath, bool feedbackRequired = false, Func<DateTime>? utcNow = null)
    {
        _catalog = catalog; _backend = backend; _path = ownershipPath; _feedbackRequired = feedbackRequired; _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _gate = ownershipPath == DefaultPath ? DefaultGate : new SemaphoreSlim(1, 1);
    }

    public static AiTweakRuntimeHealth? ReadHealth() => HealthSnapshot.TryRead();

    private void RequireLiveTweakWriteScope()
    {
        // Fake/test backends use an isolated journal and explicit test config.
        // Only the real Windows backend consults the current UI-owned config.
        if (!_feedbackRequired || _path != DefaultPath) return;
        if (!AiTweakRuntimePolicy.AllowsNewTweakWrite(
                AiSystemResourceManagerService.LoadConfig()))
            throw new InvalidOperationException(
                "AI or registry-tweak automation was disabled before native write.");
    }

    public Task RestoreAllAsync(CancellationToken token = default) =>
        TickAsync(new AiSystemRuntimeConfig(Enabled: false), true, 0, false, token);

    public Task TickAsync(AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, CancellationToken token) =>
        TickCoreAsync(config, realIdle, load, gameActive, token);

    public Task TickMeasuredAsync(AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, AiSystemPerformanceSample sample, CancellationToken token) =>
        TickCoreAsync(config, realIdle, load, gameActive, token, sample);


    private sealed class RegistryBackend : IAiTweakRuntimeBackend
    {
        private readonly TweakEngine _engine = new();
        private static readonly bool IsElevated = ReadElevation();
        private static bool ReadElevation()
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        public string DeferredReason(TweakDefinition t) =>
            t.RequiresAdmin && t.RegistryHive != RegistryHive.CurrentUser && !IsElevated
                ? "Requires administrator; waits for elevated runtime" : string.Empty;
        private void CheckAdmin(TweakDefinition t)
        {
            string reason = DeferredReason(t);
            if (reason.Length != 0) throw new UnauthorizedAccessException(reason);
        }
        public Task<string> CaptureAsync(TweakDefinition t, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CheckAdmin(t);
            // The native point read answers existence, type and value in one
            // query. The managed reader below enumerates every value name of the
            // key merely to prove this one name exists.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                t.RegistryHive!.Value, RegistryView.Registry64, t.RegistryPath!, t.RegistryValueName!);
            if (reading is { } answer)
            {
                if (!answer.Present) return Task.FromResult("missing");
                if (answer.Kind != (int)RegistryValueKind.DWord)
                    throw new InvalidOperationException("Non-DWORD original: manual review");
                return Task.FromResult("DWord:" + Convert.ToInt32(answer.Value)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            using var root = RegistryKey.OpenBaseKey(t.RegistryHive!.Value, RegistryView.Registry64);
            using var key = root.OpenSubKey(t.RegistryPath!);
            if (key == null || !key.GetValueNames().Contains(t.RegistryValueName!, StringComparer.OrdinalIgnoreCase))
                return Task.FromResult("missing");
            if (key.GetValueKind(t.RegistryValueName!) != RegistryValueKind.DWord)
                throw new InvalidOperationException("Non-DWORD original: manual review");
            return Task.FromResult("DWord:" + Convert.ToInt32(key.GetValue(t.RegistryValueName!)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        public Task<bool> IsEnabledAsync(TweakDefinition t, CancellationToken token) => t.DetectAsync(token);
        public string ExpectedSignature(TweakDefinition t) => "DWord:" + t.RegistryEnabledValue!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        private static TweakDefinition Owned(TweakDefinition t, string id) => TweakFactory.Dword(
            id, t.Section, t.Group, t.Name, t.Description, t.RegistryHive!.Value, t.RegistryPath!, t.RegistryValueName!,
            (int)t.RegistryEnabledValue!.Value, recommended: true, minWindowsBuild: t.MinWindowsBuild, requiresAdmin: t.RequiresAdmin && t.RegistryHive != RegistryHive.CurrentUser);
        public async Task ApplyAsync(TweakDefinition t, string backupId, CancellationToken token)
        {
            var owned = Owned(t, backupId);
            await _engine.DetectAsync(new[] { owned }, token).ConfigureAwait(false);
            if (!owned.IsLoaded) throw new InvalidOperationException("AI compatibility/detection failed: " + t.Id);
            owned.Pending = true;
            var errors = await _engine.ApplyAsync(new[] { owned }, token).ConfigureAwait(false);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("; ", errors));
        }
        public async Task RestoreAsync(TweakDefinition t, string backupId, string original, CancellationToken token)
        {
            var errors = await _engine.RestoreOriginalAsync(new[] { Owned(t, backupId) }, token).ConfigureAwait(false);
            if (errors.Count != 0) throw new InvalidOperationException(string.Join("; ", errors));
        }
    }
}
