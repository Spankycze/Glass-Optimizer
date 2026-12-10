using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    public static IReadOnlyList<AiSystemRuntimeItemState> ReadItemsPhase()
    {
        lock (SnapshotGate)
        {
            try
            {
                FileMetadataStamp stamp = ItemsMetadata.Read();
                if (CachedItems != null && stamp == CachedItemsStamp)
                    return CachedItems;
                // A malformed ownership file is still invalid on every GUI
                // refresh. Cache the failure by metadata stamp instead of
                // reparsing the same large broken JSON repeatedly.
                if (CachedItemsRejected &&
                    AiJournalSnapshotReadPolicy.CanReuseRejected(
                        CachedRejectedItemsStamp, stamp,
                        CachedRejectedItemsReadUtc, DateTime.UtcNow))
                    return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();

                if (!stamp.Exists)
                {
                    CachedItems = Array.Empty<AiSystemRuntimeItemState>();
                    CachedItemsStamp = stamp;
                    CachedItemsRejected = false;
                    return CachedItems;
                }

                // The UI must not publish malformed/duplicate ownership rows
                // after the FanAgent has independently failed closed. Retain
                // its last known good cache, never cache the invalid file.
                // Guard by the already cached metadata before allocating a
                // potentially oversized JSON string for display.
                if (!AiJournalSnapshotReadPolicy.TryReadStable(
                        ItemStatePath, ItemsMetadata, stamp,
                        out AiSystemRuntimeItemState[] rows,
                        out FileMetadataStamp accepted))
                {
                    CachedRejectedItemsStamp = accepted;
                    CachedRejectedItemsReadUtc = DateTime.UtcNow;
                    CachedItemsRejected = true;
                    return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();
                }
                CachedItems = rows;
                CachedItemsStamp = accepted;
                CachedItemsRejected = false;
                return CachedItems;
            }
            catch
            {
                return CachedItems ?? Array.Empty<AiSystemRuntimeItemState>();
            }
        }
    }
}

