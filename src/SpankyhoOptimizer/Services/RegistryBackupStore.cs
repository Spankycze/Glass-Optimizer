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

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Dictionary<string, RegistryBackupValue>))]
internal partial class RegistryBackupJsonContext : JsonSerializerContext
{
}

public sealed partial class RegistryBackupStore
{
    private sealed class SerializableRegistryValue
    {
        public string Kind { get; set; } = "None";
        public object? Value { get; set; }
        public SerializableRegistryValue() { }
        public SerializableRegistryValue(RegistryValueKind kind, object? value)
        {
            Kind = kind.ToString();
            Value = value;
        }
    }

    private readonly string _file;
    public RegistryBackupStore() : this(null) { }
    public RegistryBackupStore(string? file = null) => _file = file ?? Path.Combine(LogService.Root, "registry-backups.json");

    private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

    private Dictionary<string, RegistryBackupValue>? _cache;

    private async Task<Dictionary<string, RegistryBackupValue>> LoadAsync()
    {
        if (_cache != null) return _cache;
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        if (!File.Exists(_file)) return _cache = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            string json = await File.ReadAllTextAsync(_file).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize(json, typeof(Dictionary<string, RegistryBackupValue>), RegistryBackupJsonContext.Default)
                as Dictionary<string, RegistryBackupValue>
                ?? throw new InvalidDataException("Soubor původních hodnot obsahuje prázdnou zálohu.");
            return _cache = new(loaded, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            LogService.Error("rollback", "Original registry backup cannot be read: " + _file, ex);
            throw new InvalidDataException("Původní registry zálohu nelze načíst; soubor nebyl nahrazen.", ex);
        }
    }
    public async Task WarmAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try { _ = await LoadAsync(); }
        finally { _gate.Release(); }
    }

    public async Task SaveOriginalBatchAsync(IEnumerable<TweakDefinition> tweaks, CancellationToken token = default)
    {
        var items = tweaks.Where(x => x.RegistryHive.HasValue && x.RegistryPath != null && x.RegistryValueName != null).ToArray();
        if (items.Length == 0) return;
        await _gate.WaitAsync(token);
        try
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
                return;
            }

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
        finally { _gate.Release(); }
    }
    // A transaction captures every original before it mutates anything, so each
    // captured value used to rewrite the whole backup file on its own: six values
    // meant six durability barriers over the same payload (12,66 ms against
    // 1,55 ms for one). One call per transaction keeps the file content identical.
    public readonly record struct Target(
        string Id, RegistryHive Hive, string Path, string Name);

    public Task SaveOriginalAsync(string id, RegistryHive hive, string path, string name) =>
        SaveOriginalsAsync(new[] { new Target(id, hive, path, name) }, CancellationToken.None);

    public Task SaveOriginalAsync(string id, RegistryHive hive, string path, string name, CancellationToken token) =>
        SaveOriginalsAsync(new[] { new Target(id, hive, path, name) }, token);

    public async Task SaveOriginalsAsync(
        IReadOnlyList<Target> targets, CancellationToken token = default)
    {
        if (targets.Count == 0) return;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Dictionary<string, RegistryBackupValue> dictionary = await LoadAsync();
            var pending = new Dictionary<string, RegistryBackupValue>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Target target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    // A previously used ID must never silently adopt a different
                    // HKCU/HKLM hive, registry key or value name.
                    if (dictionary.TryGetValue(target.Id, out RegistryBackupValue? existing))
                    {
                        ValidateBackupTargetIdentity(target.Id, target.Hive, target.Path,
                            target.Name, existing);
                        continue;
                    }
                    if (!pending.ContainsKey(target.Id))
                        pending[target.Id] = CaptureOriginal(target);
                }
            }
            catch
            {
                // The per-value path persisted each capture as it went, so a later
                // failure never discarded an earlier original. Keep that guarantee
                // while still writing the file only once.
                await PersistAsync(dictionary, pending, CancellationToken.None)
                    .ConfigureAwait(false);
                throw;
            }
            if (pending.Count > 0)
                await PersistAsync(dictionary, pending, token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task PersistAsync(
        Dictionary<string, RegistryBackupValue> dictionary,
        Dictionary<string, RegistryBackupValue> pending,
        CancellationToken token)
    {
        if (pending.Count == 0) return;
        var persisted = new Dictionary<string, RegistryBackupValue>(dictionary, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in pending) persisted[entry.Key] = entry.Value;
        await AtomicFileService.WriteTextAsync(
            _file,
            await SerializeBackupsAsync(persisted, token).ConfigureAwait(false),
            token).ConfigureAwait(false);
        foreach (var entry in pending) dictionary[entry.Key] = entry.Value;
    }

    // The declared enabled value is the number the write path verifies after
    // storing it, so it names the value this app owns. Anything outside the
    // DWORD range is not a claim this store can check.
    private static int? AppliedDwordOf(TweakDefinition tweak)
    {
        if (tweak.RegistryEnabledValue is not long declared) return null;
        return declared is >= int.MinValue and <= int.MaxValue
            ? unchecked((int)declared)
            : null;
    }

    // For a writer that builds its own DWORD: it reports the number it verified,
    // and the record only ever gains that fact for the ID it already describes.
    public async Task RecordAppliedDwordAsync(
        string id, int appliedDword, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Dictionary<string, RegistryBackupValue> dictionary = await LoadAsync();
            if (!dictionary.TryGetValue(id, out RegistryBackupValue? stored) ||
                stored.AppliedDword == appliedDword) return;
            var updated = stored with { AppliedDword = appliedDword };
            await PersistAsync(dictionary,
                new Dictionary<string, RegistryBackupValue>(StringComparer.OrdinalIgnoreCase)
                {
                    [id] = updated
                }, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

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
