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

    internal static async Task FinalizeJournalFileAsyncPhase(string path, WriteAheadTransaction tx, string state, string? detail, CancellationToken token)
    {
        await using (await AcquireJournalGateAsync(path, token)
            .ConfigureAwait(false))
        {
            if (!File.Exists(path))
                throw new InvalidDataException(
                    "Původní transakční journal chybí: " + tx.Id);
            var current = ParseTransactionDocument(
                Path.GetFileName(path), await File.ReadAllTextAsync(path, token)
                    .ConfigureAwait(false));
            if (!MayFinalizeTransaction(tx, current, state, detail))
            {
                if (IsSameFinalization(tx, current, state, detail))
                    return; // Idempotent retry: do not rewrite stable outcome.
                throw new InvalidDataException(
                    "Transakční journal se od zahájení změnil; starý výsledek se nesmí přepsat: " +
                    tx.Id);
            }
            var updated = tx with { State = state, Detail = detail };
            await AtomicFileService.WriteTextAsync(
                path, JsonSerializer.Serialize(updated), token)
                .ConfigureAwait(false);
            var confirmed = ParseTransactionDocument(
                Path.GetFileName(path), await File.ReadAllTextAsync(path, token)
                    .ConfigureAwait(false));
            if (!IsSameFinalization(tx, confirmed, state, detail))
                throw new InvalidDataException(
                    "Finální stav transakčního journalu nebyl potvrzen zpětným čtením: " +
                    tx.Id);
        }
    }
}
