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
    private static (RegistryValueKind Kind, object? Original) DecodeOriginalSnapshot(
        RegistryBackupValue value)
    {
        if (!value.Existed)
        {
            if (value.Kind != nameof(RegistryValueKind.None) ||
                !string.IsNullOrEmpty(value.ValueBase64))
                throw new InvalidDataException(
                    "Záloha původně neexistující registry hodnoty je neplatná.");
            return (RegistryValueKind.None, null);
        }
        if (value.KeyExisted == false || string.IsNullOrWhiteSpace(value.ValueBase64))
            throw new InvalidDataException(
                "Záloha původní registry hodnoty je neúplná.");
        SerializableRegistryValue? snapshot;
        try
        {
            snapshot = JsonSerializer.Deserialize<SerializableRegistryValue>(
                Convert.FromBase64String(value.ValueBase64));
        }
        // Same contract as below: a torn or hand-edited backup line is rejected
        // as typed, identifiable corrupt data, never as a raw decoder exception.
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new InvalidDataException(
                "Záloha registry " + value.Key + ": encoded původní hodnotu nelze dekódovat.", ex);
        }
        if (snapshot is null)
            throw new InvalidDataException("Registry záloha obsahuje neplatná data.");
        if (!Enum.TryParse(snapshot.Kind, out RegistryValueKind kind) ||
            !Enum.IsDefined(kind) ||
            kind is RegistryValueKind.None or RegistryValueKind.Unknown ||
            snapshot.Kind != value.Kind)
            throw new InvalidDataException("Záloha má neplatný registry datový typ.");
        object? original;
        try { original = Denormalize(kind, snapshot.Value); }
        // A DWORD row whose stored text is not a number used to escape here as a
        // bare FormatException naming no entry; the restore paths promise a
        // typed, identifiable rejection of corrupt backup data. Overflow is the
        // other half of that same defect: text that is numeric but outside the
        // signed range throws OverflowException, not FormatException, so it left
        // the decoder as an anonymous framework error on the write path.
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new InvalidDataException(
                "Záloha registry " + value.Key + ": uložená hodnota neodpovídá deklarovanému typu " + kind + ".", ex);
        }
        return (kind, original);
    }

    public async Task<bool> RestoreAsync(string id, CancellationToken token = default,
        int? expectedAppliedDword = null, RegistryHive? expectedHive = null,
        string? expectedPath = null, string? expectedValueName = null)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!(await LoadAsync().ConfigureAwait(false)).TryGetValue(id, out var value))
                return false;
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
            using RegistryKey root = RegistryKey.OpenBaseKey(
                backupHive, RegistryView.Registry64);
            if (!value.Existed)
                return RestoreOriginallyMissingValue(root, value, expectedAppliedDword);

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
        finally { _gate.Release(); }
    }

    private static bool RegistryValuesEqual(object? actual, object? expected) => (actual, expected) switch
    {
        (byte[] a, byte[] b) => a.SequenceEqual(b),
        (string[] a, string[] b) => a.SequenceEqual(b, StringComparer.Ordinal),
        _ => Equals(actual, expected)
    };

    public async Task RestoreAllAsync()
    {
        // Take a stable snapshot of IDs under the original backup lock,
        // then release it BEFORE per-ID RestoreAsync acquires the same lock.
        string[] ids;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ids = (await LoadAsync().ConfigureAwait(false)).Keys.ToArray();
        }
        finally { _gate.Release(); }

        // Never treat partial success as a successful "Restore registry".
        // Independent entries are attempted and failed IDs are aggregated.
        await ExecuteRestoreAllTransactionAsync(
            ids, (id, token) => RestoreAsync(id, token),
            CancellationToken.None).ConfigureAwait(false);
    }

    private static object? Normalize(object? value)
    {
        if (!(value is byte[] inArray))
        {
            if (value is string[] result)
            {
                return result;
            }
            return value?.ToString();
        }
        return Convert.ToBase64String(inArray);
    }

    private static object Denormalize(RegistryValueKind kind, object? value)
    {
        string text = value?.ToString() ?? string.Empty;
        return kind switch
        {
            // The stored text is durable data that this process is not guaranteed
            // to have written. int.Parse/long.Parse answer a numeric-but-out-of-range
            // payload with OverflowException; decoding rejects it in the same typed
            // way as a non-numeric payload so no restore path sees a bare framework
            // overflow. Accepted range stays the signed one the writer produces.
            RegistryValueKind.DWord => int.TryParse(text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int dword)
                ? dword
                : throw new FormatException("REG_DWORD backup payload is not a signed 32-bit decimal number."),
            RegistryValueKind.QWord => long.TryParse(text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out long qword)
                ? qword
                : throw new FormatException("REG_QWORD backup payload is not a signed 64-bit decimal number."),
            RegistryValueKind.Binary => Convert.FromBase64String(text),
            // A MULTI_SZ written by this application is always a JSON array, so an
            // array is the only non-null shape that may decode. Anything else used to
            // fall through to an empty string array, which let a torn or hand-edited
            // record overwrite the current multi-string value with nothing and report
            // the restore as successful - silent data loss instead of the typed
            // rejection every other corrupt field gets. Absence still means the
            // zero-length REG_MULTI_SZ it was read as.
            RegistryValueKind.MultiString => value switch
            {
                null => Array.Empty<string>(),
                JsonElement { ValueKind: JsonValueKind.Null } => Array.Empty<string>(),
                JsonElement { ValueKind: JsonValueKind.Array } jsonElement =>
                    (from x in jsonElement.EnumerateArray()
                     select x.GetString() ?? string.Empty).ToArray(),
                _ => throw new FormatException("REG_MULTI_SZ backup payload is not an array of strings.")
            },
            _ => text,
        };
    }
}
