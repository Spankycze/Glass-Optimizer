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

    public async Task<bool> IsOriginalStateRestoredAsyncPhase(string id, RegistryHive expectedHive, string expectedPath, string expectedValueName, CancellationToken token)
    {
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
}
