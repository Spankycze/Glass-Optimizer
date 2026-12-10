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
