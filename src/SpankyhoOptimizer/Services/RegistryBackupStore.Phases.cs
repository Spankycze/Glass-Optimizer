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

    private async Task<(bool Handled, Dictionary<string, RegistryBackupValue> Dictionary, System.Diagnostics.Stopwatch Perf, long LoadMs, TweakDefinition[] Missing, Dictionary<string, RegistryBackupValue> Backfilled)> SaveOriginalBatchLoadPhaseAsync(TweakDefinition[] items, CancellationToken token)
    {
            var perf = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<string, RegistryBackupValue> dictionary = await LoadAsync();
            long loadMs = perf.ElapsedMilliseconds;
            ValidateBackupBatchIdentities(items, dictionary);
            var missing = items.Where(x => !dictionary.ContainsKey(x.Id)).ToArray();
            // A record captured before this field existed cannot prove which
            // DWORD the app wrote, so a re-apply fills the field from the same
            // declared value the write path verifies afterwards.
            var backfilled = new Dictionary<string, RegistryBackupValue>(StringComparer.OrdinalIgnoreCase);
            foreach (var tweak in items)
            {
                int? applied = AppliedDwordOf(tweak);
                if (applied is null ||
                    !dictionary.TryGetValue(tweak.Id, out RegistryBackupValue? stored) ||
                    stored.AppliedDword is not null) continue;
                backfilled[tweak.Id] = stored with { AppliedDword = applied };
            }
            if (missing.Length == 0)
            {
                if (backfilled.Count > 0)
                {
                    await PersistAsync(dictionary, backfilled, token).ConfigureAwait(false);
                    LogService.Info("performance", $"REG_BACKUP_APPLIED_FILLED entries={backfilled.Count}");
                }
                else
                {
                    LogService.Info("performance", $"REG_BACKUP_HIT items={items.Length} loadMs={loadMs} totalMs={perf.ElapsedMilliseconds}");
                }
              return (true, dictionary, perf, loadMs, missing, backfilled);
            }
        return (false, dictionary, perf, loadMs, missing, backfilled);
    }

    private async Task SaveOriginalBatchCapturePhaseAsync(TweakDefinition[] items, CancellationToken token, Dictionary<string, RegistryBackupValue> dictionary, System.Diagnostics.Stopwatch perf, long loadMs, TweakDefinition[] missing, Dictionary<string, RegistryBackupValue> backfilled)
    {
            var pending = new Dictionary<string, RegistryBackupValue>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in backfilled) pending[entry.Key] = entry.Value;
            foreach (var group in missing.GroupBy(x => (Hive: x.RegistryHive!.Value, Path: x.RegistryPath!)))
            {
                // The native point read answers existence, type and data with one
                // key open and one query. The managed reader below lists every
                // value name of the key - a full enumeration per group - and then
                // looks the name up twice more, which on a key such as
                // Explorer\Advanced costs around eighty registry calls for one
                // backed-up value. The handle opens lazily, so a group the native
                // core answered never touches it. An answer also proves the key
                // opened, because a key that could not be opened is no answer.
                RegistryKey? nativeBaseKey = null;
                RegistryKey? nativeKey = null;
                try
                {
                    foreach (var tweak in group)
                    {
                        token.ThrowIfCancellationRequested();
                        if (dictionary.ContainsKey(tweak.Id) || pending.ContainsKey(tweak.Id)) continue;
                        string valueName = tweak.RegistryValueName!;
                        bool existed;
                        string kind = "None";
                        string? valueBase = null;
                        bool keyExists;
                        RustNativeCore.RegistryValueReading? reading =
                            RustNativeCore.TryReadRegistryValue(group.Key.Hive, RegistryView.Registry64,
                                group.Key.Path, valueName);
                        if (reading is { } answer)
                        {
                            keyExists = true;
                            existed = answer.Present;
                            if (existed)
                            {
                                var valueKind = (RegistryValueKind)answer.Kind;
                                kind = valueKind.ToString();
                                valueBase = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                                    new SerializableRegistryValue(valueKind, Normalize(answer.Value))));
                            }
                        }
                        else
                        {
                            nativeBaseKey ??= RegistryKey.OpenBaseKey(group.Key.Hive, RegistryView.Registry64);
                            nativeKey ??= nativeBaseKey.OpenSubKey(group.Key.Path, writable: false);
                            existed = (nativeKey?.GetValueNames() ?? Array.Empty<string>())
                                .Contains(valueName, StringComparer.OrdinalIgnoreCase);
                            keyExists = nativeKey is not null;
                            if (existed && nativeKey != null)
                            {
                                object? value = nativeKey.GetValue(valueName, null,
                                    RegistryValueOptions.DoNotExpandEnvironmentNames);
                                RegistryValueKind valueKind = nativeKey.GetValueKind(valueName);
                                kind = valueKind.ToString();
                                valueBase = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
                                    new SerializableRegistryValue(valueKind, Normalize(value))));
                            }
                        }
                        pending[tweak.Id] = new RegistryBackupValue(tweak.Id, group.Key.Hive.ToString(),
                            group.Key.Path, valueName, existed, kind, valueBase, keyExists,
                            AppliedDword: AppliedDwordOf(tweak));
                    }
                }
                finally
                {
                    nativeKey?.Dispose();
                    nativeBaseKey?.Dispose();
                }
            }
            long captureMs = perf.ElapsedMilliseconds - loadMs;
            if (pending.Count > 0)
            {
                var persisted = new Dictionary<string, RegistryBackupValue>(dictionary, StringComparer.OrdinalIgnoreCase);
                foreach (var entry in pending) persisted[entry.Key] = entry.Value;
                long mergeMs = perf.ElapsedMilliseconds - loadMs - captureMs;
                string json = await SerializeBackupsAsync(persisted, token).ConfigureAwait(false);
                long serializeMs = perf.ElapsedMilliseconds - loadMs - captureMs - mergeMs;
                await AtomicFileService.WriteTextAsync(_file, json, token);
                long writeMs = perf.ElapsedMilliseconds - loadMs - captureMs - mergeMs - serializeMs;
                foreach (var entry in pending) dictionary[entry.Key] = entry.Value;
                LogService.Info("performance", $"REG_BACKUP_PHASE items={items.Length} pending={pending.Count} loadMs={loadMs} captureMs={captureMs} mergeMs={mergeMs} serializeMs={serializeMs} writeMs={writeMs} totalMs={perf.ElapsedMilliseconds}");
            }
    }
}

