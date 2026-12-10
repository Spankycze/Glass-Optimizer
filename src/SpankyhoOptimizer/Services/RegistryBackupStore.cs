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
            var (batchHandled, dictionary, perf, loadMs, missing, backfilled) = await SaveOriginalBatchLoadPhaseAsync(items, token);
            if (batchHandled) return;
            await SaveOriginalBatchCapturePhaseAsync(items, token, dictionary, perf, loadMs, missing, backfilled);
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


}
