using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class WriteAheadTransactionService
{
    // A Pending journal only proves intent; it does NOT prove that the native
    // write ever started. Restore only when our exact DWORD-on signature is
    // visible, otherwise leave Windows untouched for manual reconciliation.
    internal static RecoveryAdmission PlanRecovery(
        WriteAheadTweakItem item, TweakDefinition tweak,
        bool currentEnabled, bool exactAppliedDword)
    {
        if (!string.Equals(item.Id, tweak.Id, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(item.Name, tweak.Name, StringComparison.Ordinal) ||
            !string.Equals(item.Section, tweak.Section, StringComparison.Ordinal) ||
            (item.TechnicalTarget is not null &&
             !string.Equals(item.TechnicalTarget, tweak.TechnicalTarget, StringComparison.Ordinal)))
            return RecoveryAdmission.PreserveUnownedValue;

        if (currentEnabled == item.Previous)
            return RecoveryAdmission.AlreadyOriginal;

        // Legacy Pending journals lack a stable technical target fingerprint.
        // They can be acknowledged when already restored, but may never
        // authorize a NEW registry write to a possibly repurposed tweak ID.
        if (string.IsNullOrWhiteSpace(item.TechnicalTarget))
            return RecoveryAdmission.PreserveUnownedValue;

        if (!item.Previous && item.Target && currentEnabled &&
            exactAppliedDword &&
            tweak.SupportsSafeCrashRecovery &&
            tweak.RegistryHive.HasValue &&
            tweak.RegistryPath is not null &&
            tweak.RegistryValueName is not null &&
            tweak.RegistryEnabledValue is >= 0 and <= uint.MaxValue &&
            string.Equals(tweak.RevertMode, "OriginalRegistryValue", StringComparison.Ordinal))
            return RecoveryAdmission.RestoreExactOwnedDword;

        // OFF, non-registry and unknown signatures cannot prove ownership.
        return RecoveryAdmission.PreserveUnownedValue;
    }

    private static bool HasExactAppliedDword(TweakDefinition tweak)
    {
        if (!tweak.RegistryHive.HasValue ||
            string.IsNullOrEmpty(tweak.RegistryPath) ||
            string.IsNullOrEmpty(tweak.RegistryValueName) ||
            !tweak.RegistryEnabledValue.HasValue)
            return false;
        // The journal admission below asks for one value, so the native point
        // read answers presence, type and data with one key open and one query.
        // The managed reader instead lists every value name of the key merely to
        // prove this one name exists, and a key the native core could not open
        // or a value whose bytes contradict its declared type stays no verdict
        // rather than being reported as an absent or foreign value.
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            tweak.RegistryHive.Value, RegistryView.Registry64,
            tweak.RegistryPath, tweak.RegistryValueName);
        if (reading is { } answer)
            return answer.Present &&
                answer.Kind == (int)RegistryValueKind.DWord &&
                answer.Value is int nativeCurrent &&
                unchecked((uint)nativeCurrent) == tweak.RegistryEnabledValue.Value;
        using var root = RegistryKey.OpenBaseKey(tweak.RegistryHive.Value, RegistryView.Registry64);
        using var key = root.OpenSubKey(tweak.RegistryPath, writable: false);
        if (key is null || !key.GetValueNames().Contains(
                tweak.RegistryValueName, StringComparer.OrdinalIgnoreCase))
            return false;
        return key.GetValueKind(tweak.RegistryValueName) == RegistryValueKind.DWord &&
            key.GetValue(tweak.RegistryValueName, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) is int current &&
            unchecked((uint)current) == tweak.RegistryEnabledValue.Value;
    }

    // A Boolean detection is not proof that a DWORD registry value has
    // returned to its backed-up kind/content/absence and parent-key state.
    // Unknown/custom providers remain manual-recovery only.
    private static Task<bool> HasExactBackedUpOriginalAsync(
        TweakDefinition tweak, CancellationToken token)
    {
        if (!tweak.SupportsSafeCrashRecovery ||
            !tweak.RegistryHive.HasValue ||
            string.IsNullOrWhiteSpace(tweak.RegistryPath) ||
            string.IsNullOrWhiteSpace(tweak.RegistryValueName))
            return Task.FromResult(false);
        return TweakFactory.Backups.IsOriginalStateRestoredAsync(
            tweak.Id, tweak.RegistryHive.Value, tweak.RegistryPath,
            tweak.RegistryValueName, token);
    }

    // A later journal for the same tweak can represent a user-approved
    // change after the old Pending batch. Restoring that old snapshot would
    // then undo newer intent, even when the raw DWORD signature happens to
    // match. Two still-Pending batches for the same tweak are also ambiguous.
    internal static string? FindRecoveryJournalConflict(
        WriteAheadTransaction tx, IReadOnlyList<WriteAheadTransaction> all)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in tx.Items)
        {
            if (!ids.Add(item.Id))
                return "Dávka obsahuje stejný tweak vícekrát: " + item.Id;
        }
        foreach (var other in all)
        {
            if (string.Equals(other.Id, tx.Id, StringComparison.OrdinalIgnoreCase))
                continue;
            // Even an older unresolved FAILED journal can contain a
            // partially applied write. Its ownership is ambiguous until
            // manually reconciled, unlike an older verified terminal row.
            if (other.State != "Pending" &&
                !NeedsManualTransactionReview(other.State) &&
                other.CreatedUtc < tx.CreatedUtc)
                continue;
            foreach (var item in other.Items)
                if (ids.Contains(item.Id))
                    return "Jiná nedokončená nebo novější transakce měnila tweak " +
                        item.Id + "; automatické vrácení staršího stavu není bezpečné.";
        }
        return null;
    }

    private static WriteAheadTransaction[] ReadJournalRecoverySnapshot()
    {
        if (!Directory.Exists(Root))
            return Array.Empty<WriteAheadTransaction>();
        var all = new List<WriteAheadTransaction>();
        // Fail closed on even ONE unreadable record. Never consider a partial
        // filesystem listing authoritative enough to roll back Windows.
        foreach (string file in Directory.EnumerateFiles(Root, "*.json"))
        {
            try
            {
                all.Add(ParseTransactionDocument(
                    Path.GetFileName(file), File.ReadAllText(file)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                UnauthorizedAccessException or JsonException or ArgumentException)
            {
                throw new InvalidDataException(
                    "Nelze ověřit transakční historii pro bezpečnou obnovu: " +
                    Path.GetFileName(file), ex);
            }
        }
        return all.ToArray();
    }

    internal static bool MatchesPendingRecoverySnapshot(
        IReadOnlyList<WriteAheadTransaction> pending,
        IReadOnlyList<WriteAheadTransaction> all)
    {
        var stillPending = all.Where(t => t.State == "Pending").ToArray();
        if (pending.Count != stillPending.Length) return false;
        foreach (var tx in pending)
        {
            var matches = stillPending.Where(x =>
                string.Equals(x.Id, tx.Id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matches.Length != 1 ||
                matches[0].CreatedUtc != tx.CreatedUtc ||
                !matches[0].Items.SequenceEqual(tx.Items))
                return false;
        }
        return true;
    }


}
