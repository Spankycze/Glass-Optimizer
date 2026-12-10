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

    private static async Task<(List<TweakBatchRecord> Items, bool Readable)> ReadInternalCorePhaseAsync(CancellationToken token)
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
}

