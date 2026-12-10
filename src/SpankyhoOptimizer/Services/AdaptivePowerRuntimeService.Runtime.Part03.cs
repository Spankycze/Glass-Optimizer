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
}
