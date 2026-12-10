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
            var (gateHandled, gateResult, value, root, kind, original, resolvedAppliedDword) = await RestoreGatePhaseAsync(id, token, expectedAppliedDword, expectedHive, expectedPath, expectedValueName);
            if (gateHandled) return gateResult;
            using var rootOwner = root;
            return RestoreExistingValuePhase(root, value, kind, original, resolvedAppliedDword);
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
