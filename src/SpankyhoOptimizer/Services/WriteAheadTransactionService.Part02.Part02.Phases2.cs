using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class WriteAheadTransactionService
{

    internal static async Task RunPersistenceSmokeAsyncPhase(CancellationToken token, string id, WriteAheadTransaction tx, string path)
    {
        try
        {
            await AtomicFileService.WriteTextAsync(path, JsonSerializer.Serialize(tx), token).ConfigureAwait(false);
            if (!Pending().Any(x => x.Id == id))
                throw new InvalidOperationException("Write-ahead Pending transaction was not persisted.");
            await MarkAsync(tx, "Committed", "smoke").ConfigureAwait(false);
            if (Pending().Any(x => x.Id == id))
                throw new InvalidOperationException("Committed transaction remained pending.");

            string oldDoneId = "retention-done-" + Guid.NewGuid().ToString("N");
            string oldPendingId = "retention-pending-" + Guid.NewGuid().ToString("N");
            string oldDonePath = PathFor(oldDoneId);
            string oldPendingPath = PathFor(oldPendingId);
            var oldUtc = DateTimeOffset.UtcNow - TimeSpan.FromDays(45);
            try
            {
                var oldDone = new WriteAheadTransaction(oldDoneId, oldUtc, "Committed", Array.Empty<WriteAheadTweakItem>());
                var oldPending = new WriteAheadTransaction(oldPendingId, oldUtc, "Pending", Array.Empty<WriteAheadTweakItem>());
                await AtomicFileService.WriteTextAsync(oldDonePath, JsonSerializer.Serialize(oldDone), token).ConfigureAwait(false);
                await AtomicFileService.WriteTextAsync(oldPendingPath, JsonSerializer.Serialize(oldPending), token).ConfigureAwait(false);

                var pendingAfterPrune = Pending();
                if (File.Exists(oldDonePath))
                    throw new InvalidOperationException("Expired terminal transaction was not pruned.");
                if (!File.Exists(oldPendingPath) || !pendingAfterPrune.Any(x => x.Id == oldPendingId))
                    throw new InvalidOperationException("Pending recovery transaction was incorrectly pruned.");
            }
            finally
            {
                try { File.Delete(oldDonePath); } catch { }
                try { File.Delete(oldPendingPath); } catch { }
            }

            LogService.Info("transaction", "WRITE_AHEAD_TRANSACTION_SMOKE_OK retention=verified");
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }
}
