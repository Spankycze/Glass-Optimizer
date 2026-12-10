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

    public static async Task<TweakBatchOverviewSnapshot> ReadOverviewSnapshotAsyncPhase(int maxRecent, int maxBatches, CancellationToken token)
    {
        try
        {
            using var fileLease = await AiPowerOwnershipFileGate.AcquireAsync(PathName, token);
            token.ThrowIfCancellationRequested();
            maxRecent = ClampLimit(maxRecent);
            maxBatches = ClampLimit(maxBatches);
            // One metadata check replaces a file read + list clone + sort +
            // dictionary merge when Overview is revisited with unchanged history.
            DateTime stamp = File.GetLastWriteTimeUtc(PathName);
            if (CanReuseOverviewCache(stamp, maxRecent, maxBatches))
                return OverviewCached!;

            var all = (await ReadInternalAsync(token).ConfigureAwait(false)).Items;
            var recent = all.Take(maxRecent).ToArray();
            var latest = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            int takeBatches = Math.Min(all.Count, maxBatches);
            int[]? rentedIndices = takeBatches > 128 ? new int[takeBatches] : null;
            Span<int> orderedIndices = rentedIndices is not null
                ? rentedIndices
                : stackalloc int[Math.Max(1, takeBatches)];

            if (takeBatches > 0 && RustNativeCore.TryOrderTweakHistoryBatchesDesc(
                    all, maxBatches, orderedIndices, out int orderedCount))
            {
                for (int i = 0; i < orderedCount; i++)
                {
                    var batch = all[orderedIndices[i]];
                    ProjectBatchExpectedStates(batch, latest);
                }
            }
            else
            {
                foreach (var batch in all.Take(maxBatches).OrderByDescending(x => x.Time))
                    ProjectBatchExpectedStates(batch, latest);
            }

            var result = new TweakBatchOverviewSnapshot(recent,
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, bool>(latest));
            OverviewCached = result;
            OverviewCachedWriteUtc = CacheWriteUtc;
            OverviewCachedRecent = maxRecent;
            OverviewCachedBatches = maxBatches;
            return result;
        }
        finally { Gate.Release(); }
    }
}
