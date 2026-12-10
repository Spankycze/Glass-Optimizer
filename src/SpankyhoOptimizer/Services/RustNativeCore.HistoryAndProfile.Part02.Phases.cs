using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static bool TryOrderTweakHistoryBatchesDescPhase(
        IReadOnlyList<TweakBatchRecord> all,
        int maxBatches,
        Span<int> outIndices,
        out int writtenCount)
    {
        writtenCount = 0;
        if (all is null || !IsAvailable || Version < HistoryAndProfileAbi) return false;
        int cap = Math.Max(1, maxBatches);
        int take = Math.Min(all.Count, cap);
        if (take == 0) return true;
        if (outIndices.Length < take) return false;
        try
        {
            Span<TweakBatchSortKeyNative> keys = take <= 128
                ? stackalloc TweakBatchSortKeyNative[take]
                : new TweakBatchSortKeyNative[take];
            for (int i = 0; i < take; i++)
            {
                keys[i] = new TweakBatchSortKeyNative
                {
                    OriginalIndex = i,
                    Reserved = 0,
                    UtcTicks = all[i].Time.UtcTicks
                };
            }
            nint rc = spanky_tweak_history_order_batches_desc(
                ref MemoryMarshal.GetReference(keys),
                (nuint)take,
                cap,
                ref MemoryMarshal.GetReference(outIndices),
                (nuint)outIndices.Length);
            if (rc < 0 || rc > outIndices.Length) return false;
            writtenCount = (int)rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}

