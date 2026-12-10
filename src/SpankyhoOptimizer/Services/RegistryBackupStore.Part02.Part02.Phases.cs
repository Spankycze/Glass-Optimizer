using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private async Task<(bool Handled, bool Result, RegistryBackupValue Value, RegistryKey Root, RegistryValueKind Kind, object? Original, int? ExpectedAppliedDword)> RestoreGatePhaseAsync(string id, CancellationToken token, int? expectedAppliedDword, RegistryHive? expectedHive, string? expectedPath, string? expectedValueName)
    {
            if (!(await LoadAsync().ConfigureAwait(false)).TryGetValue(id, out var value))
                return (true, false, null!, null!, RegistryValueKind.None, null, expectedAppliedDword);
            // Never restore an old backup by ID alone when the current DWORD
            // provider supplies its exact target. Reject mismatched metadata
            // before opening a writable registry key.
            if (expectedHive.HasValue || expectedPath is not null ||
                expectedValueName is not null)
            {
                if (!expectedHive.HasValue || string.IsNullOrWhiteSpace(expectedPath) ||
                    string.IsNullOrWhiteSpace(expectedValueName))
                    throw new InvalidOperationException(
                        "Cílová registry identita pro obnovu není úplná.");
                ValidateBackupTargetIdentity(id, expectedHive.Value,
                    expectedPath, expectedValueName, value);
            }
            // A caller that knows what it wrote wins; otherwise the durable
            // record carries the applied DWORD, so "Vrátit registry" gets the
            // same ownership proof as a single-tweak revert instead of
            // restoring over a value another program wrote.
            expectedAppliedDword ??= value.AppliedDword;
            token.ThrowIfCancellationRequested();

            // Use the same strict decoder as read-only crash recovery;
            // corrupted original-value metadata must fail before writes.
            var (kind, original) = DecodeOriginalSnapshot(value);

            // The hive string is durable on-disk data, exactly like the Kind the
            // strict decoder above just rejected raw for: an unknown or numeric
            // value must answer as corrupt-backup data, not as a bare
            // ArgumentException from OpenBaseKey's caller.
            if (!Enum.TryParse<RegistryHive>(value.Hive, ignoreCase: true, out var backupHive) ||
                !Enum.IsDefined(backupHive))
                throw new InvalidDataException(
                    "Záloha registry " + value.Key + ": záznam hive je neplatný; položka nebyla obnovena.");
            var root = RegistryKey.OpenBaseKey(
                backupHive, RegistryView.Registry64);
            if (!value.Existed)
            return (true, RestoreOriginallyMissingValue(root, value, expectedAppliedDword), value, root, kind, original, expectedAppliedDword);
        return (false, false, value, root, kind, original, expectedAppliedDword);
    }

    private bool RestoreExistingValuePhase(RegistryKey root, RegistryBackupValue value, RegistryValueKind kind, object? original, int? expectedAppliedDword)
    {
            // Never fabricate an originally existing key that was removed
            // externally; the backup stores a value, not a whole subtree.
            using RegistryKey? key = root.OpenSubKey(value.Path, writable: true);
            if (key is null)
                throw new InvalidOperationException(
                    "Původní registry klíč byl odstraněn; nebudu jej vytvářet znovu.");

            // A previously existing original value can have been edited by
            // another program since our tweak was activated. For DWORD
            // tweaks, only our verified applied value may be replaced.
            bool currentExists = key.GetValueNames().Contains(
                value.Name, StringComparer.OrdinalIgnoreCase);
            RegistryValueKind currentKind = currentExists
                ? key.GetValueKind(value.Name) : RegistryValueKind.None;
            object? currentValue = currentExists
                ? key.GetValue(value.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                : null;
            bool originalAlreadyRestored = IsExactOriginalValue(
                currentExists, currentKind, currentValue, kind, original);
            bool? appliedValueMatches = expectedAppliedDword is null
                ? null
                : currentExists && MatchesExpectedAppliedDword(
                    currentKind, currentValue, expectedAppliedDword) == true;
            switch (PlanExistingValueRestore(originalAlreadyRestored, appliedValueMatches))
            {
                case ExistingValueRestoreDecision.AlreadyOriginal:
                    return true;
                case ExistingValueRestoreDecision.RefuseExternalChange:
                    throw new InvalidOperationException(
                        "Registry hodnota byla změněna mimo Optimizer; " +
                        "původní nastavení nebude přepsáno.");
                case ExistingValueRestoreDecision.RestoreOriginal:
                    break;
                default:
                    throw new InvalidOperationException("Neznámá strategie obnovy registru.");
            }

            // Minimize time between ownership check and restoration. As with
            // all registry writes, this cannot eliminate a concurrent external
            // writer completely without cooperation from that writer.
            if (expectedAppliedDword is not null &&
                CheckCurrentAppliedDword(key, value.Name, expectedAppliedDword) != true)
                throw new InvalidOperationException(
                    "Registry hodnota se změnila během obnovy; cizí zápis zůstal zachován.");

            key.SetValue(value.Name, original!, kind);
            bool exists = key.GetValueNames().Contains(
                value.Name, StringComparer.OrdinalIgnoreCase);
            object? actual = exists
                ? key.GetValue(value.Name, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames)
                : null;
            if (!exists || key.GetValueKind(value.Name) != kind ||
                !RegistryValuesEqual(actual, original))
                throw new IOException(
                    "Windows nepotvrdil obnovení původní registry hodnoty a typu.");
            return true;
    }
}

