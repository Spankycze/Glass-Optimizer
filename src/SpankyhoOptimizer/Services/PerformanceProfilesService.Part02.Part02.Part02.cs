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
            var nativePlan = TryBuildDuplicatePowerPlanCleanupPlanNative();
            DuplicatePowerPlanCleanupPlan plan;
            if (nativePlan != null)
            {
                plan = nativePlan;
            }
            else
            {
                var active = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                // Do not read or trust a partial plan inventory when this call fails.
                if (!active.Success)
                    throw new InvalidOperationException(
                        "Nelze ověřit aktivní napájecí plán; čištění duplicit bylo zablokováno.");
                var list = await ProcessRunner.RunAsync(
                    "powercfg.exe", "/list", TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                plan = BuildDuplicatePowerPlanCleanupPlan(
                    active.Success, active.StdOut + active.StdErr,
                    list.Success, list.StdOut + "\n" + list.StdErr);
            }
            if (plan.DeleteGuids.Length == 0)
                return "Žádné duplicitní Spankyho Performance plány nebyly nalezené.";

            string keep = plan.KeepGuid
                ?? throw new InvalidOperationException("Nelze určit napájecí plán k zachování.");
            // A guard that points elsewhere must be re-pointed, and a guard that
            // vanished must come back: an upgrade can leave the plan unprotected,
            // and this is the only automatic path that runs after it. Absence is
            // drift, not an opt-out — nothing persists a "guard disabled" choice,
            // and DisableAsync deletes the tasks, so no state distinguishes the two.
            // Registering only for the ACTIVE plan: arming a boot-time activation
            // of a scheme that is not running would hijack the user's choice.
            string? guarded = await PowerPlanGuardService.TryGetConfiguredGuidAsync(ct);
            bool guardMustMove = !string.IsNullOrWhiteSpace(guarded) &&
                !string.Equals(guarded, keep, StringComparison.OrdinalIgnoreCase);
            bool guardMissing = string.IsNullOrWhiteSpace(guarded) &&
                string.Equals(keep, plan.ActiveGuid, StringComparison.OrdinalIgnoreCase);
            if (guardMustMove || guardMissing)
                await PowerPlanGuardService.EnsureAsync(keep, ct);

            int removed = 0;
            foreach (string guid in plan.DeleteGuids)
            {
                ct.ThrowIfCancellationRequested();
                if (!TryEnsureDuplicatePowerPlanDeletionStillSafeNative(plan, guid))
                {
                    var current = await ProcessRunner.RunAsync(
                        "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), ct)
                        .ConfigureAwait(false);
                    EnsureDuplicatePowerPlanDeletionStillSafe(
                        plan, guid, current.Success, current.StdOut + current.StdErr);
                }
                ct.ThrowIfCancellationRequested();
                // The power manager removes a duplicated scheme through the same
                // entry point powercfg calls. The privileged tool stays for a core
                // without the export and for a scheme this process may not remove.
                bool removedWithoutProcess = Guid.TryParse(guid, out Guid scheme) &&
                    RustNativeCore.TryDeletePowerScheme(scheme, out int deleteCode) &&
                    deleteCode == 0;
                if (removedWithoutProcess)
                {
                    removed++;
                    continue;
                }
                var del = await PrivilegedProcessRunner.RunAsync(
                    "powercfg.exe", $"/delete {guid}", TimeSpan.FromSeconds(12), ct)
                    .ConfigureAwait(false);
                if (!del.Success)
                    throw new InvalidOperationException(
                        "Nelze odstranit duplicitní power plan " + guid +
                        ": " + (del.StdErr + " " + del.StdOut).Trim());
                removed++;
            }
            // Návratový kód nástroje nedokáže tvrdit, že plán zmizel:
            // PowerDeleteScheme může vrátit úspěch a ponechán zůstává i plán,
            // který správce právě používá. Bez zpětného výčtu hláška počítá
            // požadavky, ne odstranění, a věta o nezměněném aktivním plánu by
            // byla nepodložená.
            var after = RustNativeCore.TryGetPowerSchemeSnapshot();
            string confirmation;
            if (after is null)
            {
                confirmation =
                    $"Zaniklo duplicit: {removed}. Výčet po úklidu selhal, tedy nic z toho není ověřeno.";
            }
            else
            {
                var present = new HashSet<string>(
                    after.Select(x => x.Guid.ToString("D")), StringComparer.OrdinalIgnoreCase);
                var survivors = plan.DeleteGuids.Where(guid => present.Contains(guid)).ToArray();
                int confirmed = removed - survivors.Length;
                // Položky výčtu jsou hodnotové tuplice, proto se počet aktivních
                // zjišťuje délkou pole – `FirstOrDefault(...) is null` by se
                // na hodnotový typ nikdy neplatilo a maskovalo by to chybějící
                // aktivní plán.
                var activeSchemes = after.Where(x => x.Active).ToArray();
                string activeState = activeSchemes.Length != 1
                    ? $"výčet vrátil {activeSchemes.Length} aktivních plánů"
                    : string.Equals(activeSchemes[0].Guid.ToString("D"), plan.ActiveGuid,
                          StringComparison.OrdinalIgnoreCase)
                        ? "aktivní plán nebyl změněn"
                        : $"POZOR, aktivní plán je nyní {activeSchemes[0].Guid:D}";
                confirmation = survivors.Length == 0
                    ? $"Ověřeně odstraněno duplicit: {confirmed}. Zachovaný plán: {keep}. {activeState}."
                    : $"Odstraněno ověřeně {confirmed} z {removed}, stále na místě: " +
                      string.Join(", ", survivors) + $". Zachovaný plán: {keep}. {activeState}.";
            }
            return confirmation;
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
