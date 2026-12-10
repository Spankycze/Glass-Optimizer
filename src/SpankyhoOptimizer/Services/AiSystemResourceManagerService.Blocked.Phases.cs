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

    private void LoadItemsPhase()
    {
        try
        {
            // File.Exists silently returns false for some access-denied
            // conditions. Only a genuinely absent file is a first install;
            // unreadable ownership records must fail closed instead.
            try { _ = File.GetAttributes(ItemStatePath); }
            catch (FileNotFoundException)
            {
                _journalInitiallyAbsent = true;
                lock (SnapshotGate) CachedItems = Array.Empty<AiSystemRuntimeItemState>();
                return;
            }
            catch (DirectoryNotFoundException)
            {
                _journalInitiallyAbsent = true;
                lock (SnapshotGate) CachedItems = Array.Empty<AiSystemRuntimeItemState>();
                return;
            }

            // An atomic File.Move may replace the ledger between stat/read.
            // Accept only a stable, bounded file snapshot from this agent.
            if (!AiJournalSnapshotReadPolicy.TryReadStable(
                    ItemStatePath, ItemsMetadata, ItemsMetadata.Read(),
                    out AiSystemRuntimeItemState[] rows, out _))
                throw new InvalidDataException("AI ownership journal could not be read consistently and safely.");
            foreach (var row in rows)
            {
                if (row.Kind.Equals("device", StringComparison.OrdinalIgnoreCase))
                    continue;
                _items[Key(row.Kind, row.Id)] = row;
            }

            var snapshot = _items.Values.OrderBy(x => x.Kind).ThenBy(x => x.Id).ToArray();
            lock (SnapshotGate)
            {
                CachedItems = snapshot;
                CachedItemsStamp = ItemsMetadata.Read();
                CachedItemsRejected = false;
            }
            _lastPersistJson = JsonSerializer.Serialize(snapshot);
            // Only an admissible normalized checkpoint can be fast-accepted.
            // A legacy file may decode within its read limit yet expand past
            // the durable write limit when the JSON serializer escapes it.
            if (AiWriteAheadSerializationPolicy.FitsDurableJournal(
                    _lastPersistJson.Length, snapshot.Length))
                _lastDurableJournalValues = _items.Values.ToArray();
        }
        catch (Exception ex)
        {
            // An unreadable ownership journal may contain owned Windows
            // changes. Do not silently replace it with an empty journal or
            // admit more autonomous service/task/driver experiments.
            _journalLoadHealthy = false;
            _items.Clear();
            _lastError = "AI ownership journal unreadable; Windows changes paused";
            lock (SnapshotGate) CachedItems = Array.Empty<AiSystemRuntimeItemState>();
            LogService.Error("ai-system", "AI ownership journal load failed closed", ex);
        }
    }
}

