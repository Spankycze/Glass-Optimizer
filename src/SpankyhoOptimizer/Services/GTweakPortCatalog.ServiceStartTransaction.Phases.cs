using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task ExecuteServiceStartMutationPhaseAsync(
        bool disable,
        Func<CancellationToken, Task<int?>> readStart,
        Func<int, CancellationToken, Task<int>> captureOrLoadOriginal,
        Func<CancellationToken, Task<int>> loadOriginal,
        Func<int, CancellationToken, Task> changeStart,
        Func<CancellationToken, Task> ensureMayDisable,
        CancellationToken ct)
    {
        static async Task<int> GetStartAsync(
            Func<CancellationToken, Task<int?>> reader, CancellationToken token)
        {
            int actual = await reader(token).ConfigureAwait(false) ??
                throw new InvalidOperationException("Služba již neexistuje.");
            ValidateStartType(actual);
            return actual;
        }

        if (!disable)
        {
            int original = await loadOriginal(ct).ConfigureAwait(false);
            ValidateStartType(original);
            int actual = await GetStartAsync(readStart, ct).ConfigureAwait(false);
            if (actual == original) return;
            if (actual != 4)
                throw new InvalidOperationException(
                    "Služba byla mezitím změněna mimo Optimizer; její stav nebude přepsán.");
            ct.ThrowIfCancellationRequested();
            await changeStart(original, ct).ConfigureAwait(false);
            int verified = await GetStartAsync(readStart, CancellationToken.None)
                .ConfigureAwait(false);
            if (verified != original)
                throw new IOException("SCM nepotvrdil obnovu původního Start=" + original);
            return;
        }

        await ensureMayDisable(ct).ConfigureAwait(false);
        int before = await GetStartAsync(readStart, ct).ConfigureAwait(false);
        int originalStart = await captureOrLoadOriginal(before, ct).ConfigureAwait(false);
        ValidateStartType(originalStart);
        if (before != originalStart && before != 4)
            throw new InvalidOperationException(
                "Start služby se oproti původní záloze změnil mimo Optimizer.");
        ct.ThrowIfCancellationRequested();
        if (before == 4) return;

        try
        {
            await changeStart(4, ct).ConfigureAwait(false);
            int actual = await GetStartAsync(readStart, ct).ConfigureAwait(false);
            if (actual != 4)
                throw new IOException("SCM nepotvrdil vypnutí služby.");
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception mutationError)
        {
            try
            {
                int current = await GetStartAsync(readStart, CancellationToken.None)
                    .ConfigureAwait(false);
                if (current != originalStart)
                {
                    if (current != 4)
                        throw new InvalidOperationException(
                            "Služba má cizí mezistav; automatický rollback je zablokován.");
                    await changeStart(originalStart, CancellationToken.None).ConfigureAwait(false);
                    int verified = await GetStartAsync(readStart, CancellationToken.None)
                        .ConfigureAwait(false);
                    if (verified != originalStart)
                        throw new IOException("SCM nepotvrdil rollback původního typu spuštění.");
                }
            }
            catch (Exception restoreError)
            {
                throw new AggregateException(
                    "Změna služby i návrat původního typu spuštění selhaly.",
                    mutationError, restoreError);
            }
            throw;
        }
    }
}

