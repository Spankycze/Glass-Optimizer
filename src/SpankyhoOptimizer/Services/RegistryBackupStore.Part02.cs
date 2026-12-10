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
    // One query answers existence, type and data here, where the managed reader
    // opens the key, enumerates every value name of it and then looks this one
    // name up twice more. The original captured here is what a later restore
    // writes back, so the row is decoded by the same reader the inventory uses
    // and a key the native core could not read keeps the managed path instead of
    // guessing.
    private static RegistryBackupValue CaptureOriginal(Target target)
    {
        bool flag;
        string kind = "None";
        string? valueBase = null;
        bool keyExists;
        RustNativeCore.RegistryValueReading? singleReading =
            RustNativeCore.TryReadRegistryValue(target.Hive, RegistryView.Registry64,
                target.Path, target.Name);
        if (singleReading is { } answer)
        {
            keyExists = true;
            flag = answer.Present;
            if (flag)
            {
                var answerKind = (RegistryValueKind)answer.Kind;
                kind = answerKind.ToString();
                valueBase = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                    new SerializableRegistryValue(answerKind, Normalize(answer.Value))));
            }
        }
        else
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(target.Hive, RegistryView.Registry64);
            using RegistryKey? key = baseKey.OpenSubKey(target.Path, writable: false);
            flag = (key?.GetValueNames() ?? Array.Empty<string>())
                .Contains<string>(target.Name, StringComparer.OrdinalIgnoreCase);
            keyExists = key is not null;
            if (flag && key != null)
            {
                object? value = key.GetValue(target.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                RegistryValueKind valueKind = key.GetValueKind(target.Name);
                kind = valueKind.ToString();
                valueBase = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(new SerializableRegistryValue(valueKind, Normalize(value))));
            }
        }
        return new RegistryBackupValue(target.Id, target.Hive.ToString(), target.Path,
            target.Name, flag, kind, valueBase, keyExists);
    }

    private static async Task<string> SerializeBackupsAsync(
        Dictionary<string, RegistryBackupValue> value,
        CancellationToken token = default)
    {
        await using var stream = new MemoryStream();
        await JsonSerializer.SerializeAsync(
            stream,
            value,
            typeof(Dictionary<string, RegistryBackupValue>),
            RegistryBackupJsonContext.Default,
            token).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public Task<bool> RestoreAsync(string id) => RestoreAsync(id, CancellationToken.None);

    // A recorded original is the only proof that Optimizer, not Windows or
    // another program, put a blocking value there. Without this the caller
    // cannot tell "already blocked by us" from "someone else already blocks it",
    // and adopting a foreign setting would claim ownership of a state we never
    // created. Reads the same dictionary the restore paths use, under the gate.
    internal async Task<bool> HasOriginalAsync(string id, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try { return (await LoadAsync().ConfigureAwait(false)).ContainsKey(id); }
        finally { _gate.Release(); }
    }

    // Recovery must compare the COMPLETE original value and registry key
    // existence, not merely DetectAsync's ON/OFF Boolean projection.
    // This read-only API never creates or mutates a Windows registry key.
    public async Task<bool> IsOriginalStateRestoredAsync(
        string id, RegistryHive expectedHive, string expectedPath,
        string expectedValueName, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!(await LoadAsync().ConfigureAwait(false)).TryGetValue(id, out var saved))
                return false;
            ValidateBackupTargetIdentity(id, expectedHive, expectedPath,
                expectedValueName, saved);
            token.ThrowIfCancellationRequested();
            var (kind, original) = DecodeOriginalSnapshot(saved);
            // One query answers presence, type and value here, where the managed
            // reader enumerates every value name of the key and then looks this
            // name up twice more. The predicate itself is untouched, and a key the
            // native core could not open still runs through the reader that tells
            // an unreadable key from a missing value.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                expectedHive, RegistryView.Registry64, expectedPath, expectedValueName);
            if (reading is { } answer)
                return MatchesCompleteOriginalSnapshot(
                    saved, true, answer.Present,
                    answer.Present ? (RegistryValueKind)answer.Kind : RegistryValueKind.None,
                    answer.Present ? answer.Value : null, kind, original);
            using RegistryKey root = RegistryKey.OpenBaseKey(expectedHive, RegistryView.Registry64);
            using RegistryKey? key = root.OpenSubKey(expectedPath, writable: false);
            bool present = key is not null && key.GetValueNames().Contains(
                expectedValueName, StringComparer.OrdinalIgnoreCase);
            RegistryValueKind actualKind = present
                ? key!.GetValueKind(expectedValueName) : RegistryValueKind.None;
            object? current = present
                ? key!.GetValue(expectedValueName, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames)
                : null;
            return MatchesCompleteOriginalSnapshot(
                saved, key is not null, present, actualKind, current,
                kind, original);
        }
        finally { _gate.Release(); }
    }

    // Isolated tests exercise this EXACT production predicate without
    // touching the user's live registry or backup files.
    internal static bool MatchesCompleteOriginalSnapshot(
        RegistryBackupValue saved, bool currentKeyExists,
        bool currentValueExists, RegistryValueKind currentKind, object? currentValue,
        RegistryValueKind originalKind, object? originalValue)
    {
        // Unknown key history is insufficient to certify an interrupted
        // transaction recovered (legacy backups remain usable manually).
        if (saved.KeyExisted != currentKeyExists ||
            !saved.KeyExisted.HasValue) return false;
        return saved.Existed
            ? IsExactOriginalValue(currentValueExists, currentKind, currentValue,
                originalKind, originalValue)
            : !currentValueExists && originalKind == RegistryValueKind.None;
    }


}
