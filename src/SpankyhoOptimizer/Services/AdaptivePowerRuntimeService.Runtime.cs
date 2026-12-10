using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{
    public sealed record ManagedPowerSetting(string Name, int Original, int Current);

    // A compact, read-only view of settings *actually owned and read-back verified*
    // by the independent FanAgent, not a generic list of recommended catalog values.
    public static IReadOnlyList<ManagedPowerSetting> ReadManagedSettings(string? activeGuid)
    {
        if (string.IsNullOrWhiteSpace(activeGuid)) return Array.Empty<ManagedPowerSetting>();
        try
        {
            if (!File.Exists(AiPowerPath)) return Array.Empty<ManagedPowerSetting>();
            var rows = JsonSerializer.Deserialize<Dictionary<string, AiPowerOwnership>>(
                File.ReadAllText(AiPowerPath));
            if (rows == null) return Array.Empty<ManagedPowerSetting>();
            var result = new List<ManagedPowerSetting>();
            foreach (var item in rows.Values)
            {
                if (!item.Managed || item.Suppressed ||
                    !string.Equals(item.Guid, activeGuid, StringComparison.OrdinalIgnoreCase) ||
                    !TryReadAcSetting(item.Guid, item.Setting, out int actual) ||
                    actual != item.Applied) continue;
                string name = item.Setting.ToLowerInvariant() switch
                {
                    EppSetting => "CPU EPP",
                    BoostSetting => "CPU Boost",
                    "893dee8e-2bef-41e0-89c6-b55d0929964c" => "CPU min %",
                    "bc5038f7-23e0-4960-96da-33abaf5935ec" => "CPU max %",
                    "8baa4a8a-14c6-4451-8e8b-14bdbd197537" => "CPPC",
                    "5d76a2ca-e8c0-402f-a133-2158492d58ad" => "CPU idle",
                    "94d3a615-a899-4ac5-ae2b-e4d8f634367f" => "Chlazení",
                    "0cc5b647-c1df-4637-891a-dec35c318583" => "Core parking min %",
                    "ea062031-0e34-4ff1-9b6d-eb1059334028" => "Core parking max %",
                    "465e1f50-b610-473a-ab58-00d1077dc418" => "CPU perf increase",
                    "40fbefc7-2e9d-4d25-a185-0cfd8574bac6" => "CPU perf decrease",
                    "06cadf0e-64ed-448a-8927-ce7bf90eb35d" => "CPU increase threshold",
                    "12a0ab44-fe28-4fa9-b3bd-4b64f44960a6" => "CPU decrease threshold",
                    "4d2b0152-7d5c-498b-88e2-34345392a2c5" => "CPU perf check",
                    "984cf492-3bed-4488-a8f9-4286c97bf5aa" => "CPU increase time",
                    "d8edeb9b-95cf-4f95-a73c-b061973693c8" => "CPU decrease time",
                    _ => "CPU " + item.Setting[..8]
                };
                result.Add(new(name, item.Original, actual));
            }
            return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex)
        {
            LogService.Error("power", "AI-managed power settings read failed", ex);
            return Array.Empty<ManagedPowerSetting>();
        }
    }

    private sealed record AiPowerOwnership(string Guid, string Setting, int Original, int Applied, bool Managed, bool Suppressed);
    private static readonly SemaphoreSlim AiPowerGate = new(1, 1);
    private static string AiPowerPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer", "ai-power-ownership.json");

    // The Rust host keys the same snapshot lowercased. Case has to be ignored on
    // both sides or a differently cased row reads as "no previous override" and
    // the AI writes over a value the user owns.
    private static async Task<Dictionary<string, AiPowerOwnership>> LoadAiPowerAsync(CancellationToken token)
    {
        if (!File.Exists(AiPowerPath)) return new(StringComparer.OrdinalIgnoreCase);
        // Corruption must fail closed: never overwrite unknown originals.
        var loaded = JsonSerializer.Deserialize<Dictionary<string, AiPowerOwnership>>(
            await File.ReadAllTextAsync(AiPowerPath, token).ConfigureAwait(false))
            ?? throw new InvalidOperationException("AI power ownership snapshot invalid");
        return new(loaded, StringComparer.OrdinalIgnoreCase);
    }
    private static Task SaveAiPowerAsync(Dictionary<string, AiPowerOwnership> rows, CancellationToken token) =>
        AtomicFileService.WriteTextAsync(
            AiPowerPath, JsonSerializer.Serialize(CanonicalizeOwnershipKeys(rows)), token);

    private static Dictionary<string, AiPowerOwnership> CanonicalizeOwnershipKeys(
        Dictionary<string, AiPowerOwnership> rows)
    {
        var canonical = new Dictionary<string, AiPowerOwnership>(rows.Count, StringComparer.Ordinal);
        foreach (var row in rows.Values)
        {
            string key = OwnershipKey(row.Guid, row.Setting);
            // Two rows for one setting with different originals cannot be merged
            // without guessing, and the host refuses to read such a snapshot.
            if (canonical.TryGetValue(key, out var existing) && existing != row)
                throw new InvalidOperationException(
                    "AI power ownership snapshot obsahuje stejnou páku dvakrát");
            canonical[key] = row;
        }
        return canonical;
    }

    private static string OwnershipKey(string guid, string setting) =>
        (guid + "|" + setting).ToLowerInvariant();

    private static async Task SetVerifiedPowerAsync(string guid, string setting, int value, CancellationToken token)
    {
        string toolError = string.Empty;
        // PowerWriteACValueIndex is the call behind the tool and the read-back
        // below is the verdict either way, so a refused write only runs powercfg.
        if (!TryWriteAcValueNative(guid, setting, value))
        {
            var write = await PrivilegedProcessRunner.RunAsync("powercfg.exe",
                $"/setacvalueindex {guid} {CpuSubgroup} {setting} {value}", TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
            toolError = write.StdErr;
            if (!write.Success)
                throw new InvalidOperationException("AI power read-back failed: " + setting + " " + toolError);
        }
        if (!TryReadAcSetting(guid, setting, out int actual) || actual != value)
            throw new InvalidOperationException("AI power read-back failed: " + setting + " " + toolError);
    }

    /// Writes one AC value of a scheme through the power API instead of a process,
    /// resolving the same GUIDs `TryReadAcSetting` reads back. A negative value or
    /// an unresolved GUID gives no answer, so the tool path still runs.
    private static bool TryWriteAcValueNative(string guid, string setting, int value)
    {
        if (value < 0) return false;
        return Guid.TryParse(guid, out Guid schemeGuid) &&
            Guid.TryParse(CpuSubgroup, out Guid subgroupGuid) &&
            Guid.TryParse(setting, out Guid settingGuid) &&
            RustNativeCore.TryWriteAcPowerValueIndex(schemeGuid, subgroupGuid, settingGuid, (uint)value, out int code) &&
            code == 0;
    }

    /// `powercfg /setactive <guid>` is `PowerSetActiveScheme` with that scheme.
    private static bool TryActivateSchemeNative(string guid) =>
        Guid.TryParse(guid, out Guid schemeGuid) && RustNativeCore.TrySetActivePowerScheme(schemeGuid);

    // Only called within RunAiPowerTransactionAsync. Ownership must not be
    // released between EPP, Boost and /setactive: another UI/RuntimeHost
    // restore would otherwise observe and revert a half-applied profile.
    private static async Task<bool> MutateAiSettingAsync(string guid, string setting, int value,
        CancellationToken token, bool aiEppControlEnabled = false)
    {
            if (!TryReadAcSetting(guid, setting, out int current))
                return false; // missing setting has no verifiable original
            var rows = await LoadAiPowerAsync(token).ConfigureAwait(false);
            string key = OwnershipKey(guid, setting);
            rows.TryGetValue(key, out var previous);
            bool autonomousEpp = aiEppControlEnabled &&
                string.Equals(setting, EppSetting, StringComparison.OrdinalIgnoreCase);
            // Stejný pravidlo jako rustový `mutate_setting`: návrat na základ
            // plánu (boot/logon guard nebo vypínací restore) není ruční zásah,
            // jinak by se AI po každém restartu Windows vypnula sama.
            if (previous is { Suppressed: true } && !autonomousEpp &&
                !(current == previous.Original && current != previous.Applied)) return false;
            if (previous is { Managed: true } && current != previous.Applied &&
                current != previous.Original && !autonomousEpp)
            {
                rows[key] = previous with { Managed = false, Suppressed = true };
                await SaveAiPowerAsync(rows, token).ConfigureAwait(false);
                LogService.Error("power", "AI_POWER_MANUAL_OVERRIDE suppressed " + key, null);
                return false;
            }
            if (current == value) return false;
            // When AI retakes an EPP that was previously overridden, the
            // *current* value becomes the rollback baseline. Otherwise an
            // already owned, unmodified setting keeps its original baseline.
            int original = ChooseOwnershipOriginal(previous, current, autonomousEpp);
            var row = new AiPowerOwnership(guid, setting,
                original, value, true, false);
            rows[key] = row;
            await SaveAiPowerAsync(rows, token).ConfigureAwait(false); // durable original before mutation
            try
            {
                await SetVerifiedPowerAsync(guid, setting, value, token).ConfigureAwait(false);
                return true;
            }
            catch (Exception failure)
            {
                using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                string? rollbackError = null;
                string? journalError = null;
                try
                {
                    await SetVerifiedPowerAsync(guid, setting, current, rollback.Token).ConfigureAwait(false);
                }
                catch (Exception compensation)
                {
                    rollbackError = compensation.Message;
                }
                // Deník se musí vrátit i když se nepodařilo vrátit živou hodnotu.
                // Jinak řádek zůstává Managed s Applied, které nikdy nesedělo, a
                // příští obnova z toho odvodí ruku uživatele a AI vypne.
                try
                {
                    if (previous == null) rows.Remove(key); else rows[key] = previous;
                    await SaveAiPowerAsync(rows, rollback.Token).ConfigureAwait(false);
                }
                catch (Exception journal)
                {
                    journalError = journal.Message;
                }
                LogService.Error("power",
                    $"AI_POWER_MUTATE_FAILED key={key} value={value} puvodni={current} " +
                    (rollbackError == null ? "navrat=hodnota " : $"navrat=selhal: {rollbackError}; ") +
                    (journalError == null ? "denik=vrcen" : $"denik=nezvrcen: {journalError}"),
                    failure);
                if (rollbackError != null || journalError != null)
                {
                    throw new InvalidOperationException(
                        $"AI zápis {setting} selhal: {failure.Message}; " +
                        (rollbackError != null ? $"návrat hodnoty selhal: {rollbackError}; " : string.Empty) +
                        (journalError != null ? $"návrat deníku selhal: {journalError}" : string.Empty),
                        failure);
                }
                throw;
            }
    }

    // Both lock layers cover the entire two-setting native transaction.
    // The in-process semaphore is always acquired first (matching Restore),
    // which prevents circular waits with the cross-process file lease.
    internal static async Task<T> RunAiPowerTransactionAsync<T>(
        string ownershipPath, Func<CancellationToken, Task<T>> operation,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        long gateStart = Stopwatch.GetTimestamp();
        await AiPowerGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            double localWaitMs = Stopwatch.GetElapsedTime(gateStart).TotalMilliseconds;
            long leaseStart = Stopwatch.GetTimestamp();
            using var ownershipLease = await AiPowerOwnershipFileGate.AcquireAsync(
                ownershipPath, token).ConfigureAwait(false);
            double leaseWaitMs = Stopwatch.GetElapsedTime(leaseStart).TotalMilliseconds;
            if (localWaitMs >= 200 || leaseWaitMs >= 200)
                LogService.Info("power", $"AI_POWER_GATE_SLOW localWaitMs={localWaitMs:F1} leaseWaitMs={leaseWaitMs:F1}");
            return await operation(token).ConfigureAwait(false);
        }
        finally { AiPowerGate.Release(); }
    }

    public static async Task RestoreAllAiSettingsAsync(CancellationToken token = default)
    {
        await RunAiPowerTransactionAsync(AiPowerPath, async ct =>
        {
            await RestoreAllAiSettingsCoreAsync(ct).ConfigureAwait(false);
            return true;
        }, token).ConfigureAwait(false);
    }


    private static Task<bool> ApplyAsync(
        string guid, int epp, int boost, AdaptiveRampTargets ramp, CancellationToken token) =>
        RunPlanScopedPowerMutationAsync(
            AiPowerPath, guid,
            () => TryGetActiveSpankyScheme(out string? active) ? active : null,
            async ct =>
            {
                // All ramp levers switch in one transaction. A half-applied mode
                // (short check step with a late clock hold) is exactly the
                // micro-stutter the ramp exists to remove.
                bool changed = await MutateAiSettingAsync(
                    guid, EppSetting, epp, ct, aiEppControlEnabled: true).ConfigureAwait(false);
                changed |= await MutateAiSettingAsync(guid, BoostSetting, boost, ct).ConfigureAwait(false);
                changed |= await MutateAiSettingAsync(
                    guid, PerfIncThresholdSetting, ramp.IncThreshold, ct).ConfigureAwait(false);
                changed |= await MutateAiSettingAsync(
                    guid, PerfCheckSetting, ramp.PerfCheckMs, ct).ConfigureAwait(false);
                changed |= await MutateAiSettingAsync(
                    guid, PerfDecTimeSetting, ramp.DecTime, ct).ConfigureAwait(false);
                changed |= await MutateAiSettingAsync(
                    guid, CoreParkMinSetting, ramp.CoreMin, ct).ConfigureAwait(false);
                return changed;
            },
            async ct =>
            {
                if (TryActivateSchemeNative(guid)) return;
                var refresh = await PrivilegedProcessRunner.RunAsync(
                    "powercfg.exe", $"/setactive {guid}",
                    TimeSpan.FromSeconds(8), ct).ConfigureAwait(false);
                if (!refresh.Success)
                    throw new InvalidOperationException("AI adaptive refresh failed");
            },
            RestoreAllAiSettingsCoreAsync,
            token);


    // Chyba registru a „aktivní plán není náš“ mají stejný návratový tvar, ale
    // patnáct volajících se na ně ptá jinak. Značka se tiskne jen na hraně
    // přechodu, jinak by trvalý stav zaplavil kanál v každém ticku.
    private static int _activeSchemeFaultReported;

    // Stejný důvod jako u aktivního plánu: selhání registru a chybějící
    // přepětí se vracejí jako `false`, ale příští obnova z toho odvodí jiný
    // závěr.
    private static int _acSettingFaultReported;


}
