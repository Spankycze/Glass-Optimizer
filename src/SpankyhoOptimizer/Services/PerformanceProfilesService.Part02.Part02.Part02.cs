using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{
    public static async Task<string> CleanupDuplicatePowerPlansAsync(CancellationToken token = default)
    {
        return await OperationCoordinator.RunExclusiveAsync("power-duplicate-cleanup", async ct =>
        {
            var (planHandled, planResult, plan) = await CleanupDuplicatePlanBuildPhaseAsync(ct);
            if (planHandled) return planResult;
            string keep = plan.KeepGuid
                ?? throw new InvalidOperationException("Nelze určit napájecí plán k zachování.");
            await CleanupDuplicateGuardPhaseAsync(keep, plan, ct);
            int removed = await CleanupDuplicateDeletePhaseAsync(plan, ct);
            return CleanupDuplicateConfirmPhaseAsync(plan, keep, removed);
        }, TimeSpan.FromSeconds(45), token);
    }

    public static Task<string> GetNicPerformanceSummaryAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        int generation;
        lock (NicCacheLock)
        {
            generation = _nicCapabilityGeneration;
            if (_nicSummaryCache != null && DateTime.UtcNow - _nicSummaryAt < TimeSpan.FromSeconds(30))
                return Task.FromResult(_nicSummaryCache);
        }
        token.ThrowIfCancellationRequested();
        var adapters = RustNativeCore.TryGetNetworkAdapterSnapshot();
        string summary;
        if (adapters == null)
            summary = "Informace o síťových adaptérech nejsou dostupné.";
        else
        {
            var active = adapters.Where(x => x.Status == 1 && x.Type is not 24 and not 131)
                .OrderByDescending(x => x.Speed).ToArray();
            summary = active.Length == 0
                ? "Nebyl nalezen aktivní síťový adaptér."
                : string.Join(Environment.NewLine, active.Select(x =>
                    $"{x.Name} | {(x.Speed > 0 ? FormatLinkSpeed((long)Math.Min(x.Speed, (ulong)long.MaxValue)) : "neznámá rychlost")}"));
        }
        token.ThrowIfCancellationRequested();
        lock (NicCacheLock)
        {
            if (generation != _nicCapabilityGeneration)
                throw new InvalidOperationException("Stav síťové karty se během načítání změnil; opakujte načtení.");
            _nicSummaryCache = summary;
            _nicSummaryAt = DateTime.UtcNow;
        }
        return Task.FromResult(summary);
    }

    public static Task<string> GetNicTuningReadbackAsync(CancellationToken token = default)
        => Task.Run(() => NativeNicTuningService.ReadSummary(token), token);

    public static void InvalidateNicCache()
    {
        lock (NicCacheLock)
        {
            _nicSummaryCache = null;
            _nicSummaryAt = default;
            _nicCapabilityCache = null;
            _nicCapabilityAt = default;
            _nicCapabilityInFlight = null;
            _nicCapabilityPersistentChecked = false;
            _nicCapabilityGeneration++;
        }
        NativeNicTuningService.InvalidateAdvancedPropertyCache();
        PersistentHardwareCacheService.Remove(NicCapabilityPersistentKey);
    }

    private static Task<string> RunNicMutationAsync(Func<CancellationToken, string> mutation,
        TimeSpan timeout, CancellationToken token)
        => OperationCoordinator.RunExclusiveAsync("nic-mutation",
            ct => ExecuteNicMutationAsync(mutation, ct), timeout, token);

    internal static async Task<NicWorkflowLease> BeginNicWorkflowAsync(CancellationToken token = default)
        => new(await OperationCoordinator.AcquireExclusiveAsync("nic-mutation",
            TimeSpan.FromSeconds(90), token).ConfigureAwait(false));

    public static Task<string> ApplyNicPerformanceProfileAsync(CancellationToken token = default)
        => RunNicMutationAsync(NativeNicTuningService.ApplyPerformanceProfile, TimeSpan.FromSeconds(90), token);

    public static Task<string> SetNicAdvancedToggleAsync(string[] names, bool enabled, CancellationToken token = default)
        => RunNicMutationAsync(ct => NativeNicTuningService.SetPropertyEnabled(names, enabled, ct), TimeSpan.FromSeconds(85), token);

    public static Task<string> SetNicAdvancedValueAsync(string[] names, string value, CancellationToken token = default)
        => RunNicMutationAsync(ct => NativeNicTuningService.SetProperty(names, value, ct), TimeSpan.FromSeconds(85), token);

    // Validate the card's adapter inside the mutation gate, not before queuing.
    public static Task<string> SetNicAdvancedToggleForAdapterAsync(string[] names, bool enabled, string adapterName, CancellationToken token = default)
        => RunNicMutationAsync(ct => NativeNicTuningService.SetPropertyEnabled(names, enabled,
            adapterName ?? string.Empty, ct), TimeSpan.FromSeconds(85), token);

    public static Task<string> SetNicAdvancedValueForAdapterAsync(string[] names, string value, string adapterName, CancellationToken token = default)
        => RunNicMutationAsync(ct => NativeNicTuningService.SetProperty(names, value,
            adapterName ?? string.Empty, ct), TimeSpan.FromSeconds(85), token);

    public static Task<IReadOnlyDictionary<string, string>> GetNicCapabilitiesAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Task<IReadOnlyDictionary<string, string>> shared;
        lock (NicCacheLock)
        {
            // Capability discovery is WMI/CIM-heavy (~150-200 ms on the target machine). Mutations explicitly invalidate this cache,
            // so keep a longer warm window to make repeated Network navigation effectively free.
            if (_nicCapabilityCache != null && DateTime.UtcNow - _nicCapabilityAt < TimeSpan.FromMinutes(10))
            {
                if (CachedNicAdapterStillActive(_nicCapabilityCache))
                    return Task.FromResult(_nicCapabilityCache);
                _nicCapabilityCache = null;
                _nicCapabilityAt = default;
            }

            if (!_nicCapabilityPersistentChecked)
            {
                _nicCapabilityPersistentChecked = true;
                if (PersistentHardwareCacheService.TryReadMachineStable<Dictionary<string, string>>(
                        NicCapabilityPersistentKey, NicCapabilityPersistentTtl, out var persisted) &&
                    persisted is { Count: > 0 })
                {
                    var cached = new Dictionary<string, string>(persisted, StringComparer.OrdinalIgnoreCase);
                    if (CachedNicAdapterStillActive(cached))
                    {
                        _nicCapabilityCache = cached;
                        _nicCapabilityAt = DateTime.UtcNow;
                        LogService.Info("performance", $"NIC_CAPABILITY_PERSISTENT_HIT count={cached.Count}");
                        return Task.FromResult<IReadOnlyDictionary<string, string>>(cached);
                    }
                    NativeNicTuningService.InvalidateAdvancedPropertyCache();
        PersistentHardwareCacheService.Remove(NicCapabilityPersistentKey);
                    LogService.Info("performance", "NIC_CAPABILITY_PERSISTENT_STALE adapterChanged=true");
                }
            }

            if (_nicCapabilityInFlight == null)
            {
                int generation = _nicCapabilityGeneration;
                _nicCapabilityInFlight = LoadNicCapabilitiesSharedAsync(generation);
            }
            shared = _nicCapabilityInFlight;
        }

        return token.CanBeCanceled ? shared.WaitAsync(token) : shared;
    }

    private static bool CachedNicAdapterStillActive(IReadOnlyDictionary<string, string> cached)
        => cached.TryGetValue("Adapter", out string? adapter) && !string.IsNullOrWhiteSpace(adapter) &&
           string.Equals(adapter, NativeNicTuningService.FindPrimaryAdapterNameFast(), StringComparison.OrdinalIgnoreCase);

    private static async Task<IReadOnlyDictionary<string, string>> LoadNicCapabilitiesSharedAsync(int generation)
    {
        try
        {
            var value = await Task.Run(() => NativeNicTuningService.ReadCapabilities(CancellationToken.None)).ConfigureAwait(false);
            lock (NicCacheLock)
            {
                if (generation != _nicCapabilityGeneration)
                    throw new InvalidOperationException("Stav síťové karty se během načítání změnil; opakujte načtení.");
                _nicCapabilityCache = value;
                _nicCapabilityAt = DateTime.UtcNow;
                var persisted = new Dictionary<string, string>(value, StringComparer.OrdinalIgnoreCase);
                PersistentHardwareCacheService.WriteMachineStable(NicCapabilityPersistentKey, persisted);
            }
            return value;
        }
        finally
        {
            lock (NicCacheLock)
            {
                if (generation == _nicCapabilityGeneration)
                    _nicCapabilityInFlight = null;
            }
        }
    }
}
