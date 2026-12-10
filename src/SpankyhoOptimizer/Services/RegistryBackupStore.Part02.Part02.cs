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
        return DecodeOriginalSnapshotPhase(value);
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
