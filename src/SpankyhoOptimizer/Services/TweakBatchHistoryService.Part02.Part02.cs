using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakBatchHistoryService
{
    private static async Task<(List<TweakBatchRecord> Items, bool Readable)> ReadInternalAsync(CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(PathName))
            {
                Cache = null;
                OverviewCached = null;
                return (new(), true);
            }
            DateTime writeUtc = File.GetLastWriteTimeUtc(PathName);
            if (Cache != null && writeUtc == CacheWriteUtc) return (new List<TweakBatchRecord>(Cache), true);
            OverviewCached = null;
            string json = await File.ReadAllTextAsync(PathName, token);
            var loaded = JsonSerializer.Deserialize(json, OptimizerJsonContext.Default.ListTweakBatchRecord) ?? new();

            bool sanitized = false;
            var cleaned = new List<TweakBatchRecord>(loaded.Count);
            foreach (var batch in loaded)
            {
                var items = batch.Items
                    .Where(item => !IsSyntheticItem(item))
                    .ToArray();

                if (items.Length != batch.Items.Count)
                    sanitized = true;
                if (items.Length == 0)
                {
                    sanitized = true;
                    continue;
                }

                cleaned.Add(items.Length == batch.Items.Count ? batch : batch with { Items = items });
            }

            if (sanitized)
            {
                await AtomicFileService.WriteTextAsync(
                    PathName,
                    JsonSerializer.Serialize(cleaned, OptimizerJsonContext.Default.ListTweakBatchRecord),
                    token).ConfigureAwait(false);
                loaded = cleaned;
                writeUtc = File.GetLastWriteTimeUtc(PathName);
                LogService.Info("history", $"TWEAK_HISTORY_SANITIZED removedSynthetic=true remaining={loaded.Count}");
            }

            Cache = new List<TweakBatchRecord>(loaded);
            CacheWriteUtc = writeUtc;
            return (loaded, true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (JsonException)
        {
            // Malformed JSON is quarantined by the shared helper (it logs the
            // snapshot name) so the corrupt bytes stay recoverable; only then
            // may a fresh journal replace them.
            _ = SelfHealingJsonService.ReadOrDefault(
                PathName, () => new List<TweakBatchRecord>(),
                OptimizerJsonContext.Default.ListTweakBatchRecord, "history");
            if (File.Exists(PathName)) return (new(), false);
            Cache = null;
            OverviewCached = null;
            return (new(), true);
        }
        catch (Exception ex)
        {
            // A file that exists but cannot be read is not "no history". An
            // empty list here would let the next write replace the journal and
            // silently destroy every batch the user could still restore.
            OverviewCached = null;
            LogService.Error("history", "TWEAK_HISTORY_READ_FAILED preserve=true", ex);
            return (new(), false);
        }
    }

    private static int ClampLimit(int requested) =>
        RustNativeCore.TryClampTweakHistoryLimit(requested, out int clamped)
            ? clamped
            : Math.Max(1, requested);

    private static int GetRetentionKeepCount(int totalCount, int maxBatches) =>
        RustNativeCore.TryGetTweakHistoryRetentionKeepCount(totalCount, maxBatches, out int keep)
            ? keep
            : Math.Min(Math.Max(0, totalCount), maxBatches <= 0 ? 120 : maxBatches);

    private static bool IsSyntheticItem(TweakBatchItem item) =>
        RustNativeCore.TryIsSyntheticTweakHistoryItem(item.Section, item.Id, out bool synthetic)
            ? synthetic
            : item.Section.Equals("smoke", StringComparison.OrdinalIgnoreCase) ||
              item.Id.StartsWith("smoke.", StringComparison.OrdinalIgnoreCase);

    private static bool GetEffectiveState(bool batchRestored, TweakBatchItem item) =>
        RustNativeCore.TryGetTweakHistoryEffectiveState(
            batchRestored, item.Restored, item.Previous, item.Applied, out bool effective)
            ? effective
            : (batchRestored || item.Restored) ? item.Previous : item.Applied;

    private static bool CanReuseOverviewCache(DateTime stamp, int maxRecent, int maxBatches)
    {
        var probe = new RustNativeCore.OverviewCacheProbeNative
        {
            ObservedWriteUtcTicks = stamp.Ticks,
            CachedOverviewWriteUtcTicks = OverviewCachedWriteUtc.Ticks,
            CachedListWriteUtcTicks = CacheWriteUtc.Ticks,
            RequestedMaxRecent = maxRecent,
            CachedMaxRecent = OverviewCachedRecent,
            RequestedMaxBatches = maxBatches,
            CachedMaxBatches = OverviewCachedBatches,
            HasOverviewCache = (byte)(OverviewCached != null ? 1 : 0),
            HasListCache = (byte)(Cache != null ? 1 : 0)
        };
        if (RustNativeCore.TryCanReuseTweakHistoryOverviewCache(in probe, out bool reusable))
            return reusable;
        return OverviewCached != null && Cache != null &&
               stamp == OverviewCachedWriteUtc && stamp == CacheWriteUtc &&
               maxRecent == OverviewCachedRecent && maxBatches == OverviewCachedBatches;
    }

    private static void ProjectBatchExpectedStates(
        TweakBatchRecord batch,
        Dictionary<string, bool> latest)
    {
        foreach (var item in batch.Items)
        {
            if (IsSyntheticItem(item))
                continue;
            if (latest.ContainsKey(item.Id)) continue;
            latest[item.Id] = GetEffectiveState(batch.Restored, item);
        }
    }

    private static TweakDefinition? Resolve(string id) => Resolver.Value.GetValueOrDefault(id);

    private static Dictionary<string, TweakDefinition> BuildResolver()
    {
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in CatalogService.EnumerateTweakSources())
        {
            foreach (var tweak in CatalogService.GetTweaks(source.Section, source.Sub))
                map.TryAdd(tweak.Id, tweak);
        }
        return map;
    }
}
