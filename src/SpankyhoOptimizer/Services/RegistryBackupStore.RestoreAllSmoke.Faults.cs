using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static async Task RunRestoreAllFaultCasesAsync(RestoreAllSmokeState state)
    {
        // 9. Duplicate same-ID entries must not mutate the same setting twice.
        state.Calls.Clear(); state.Errors.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "same", "same", "next" }, state.Succeeds, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 &&
              state.Calls.SequenceEqual(new[] { "same", "next" }), "duplicate id blocked");

        // 10. IDs compare case-insensitively (same as original backup store).
        state.Calls.Clear(); state.Errors.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(new[] { "ABC", "abc" },
                state.Succeeds, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 && state.Calls.SequenceEqual(new[] { "ABC" }),
              "case-insensitive duplicate");

        // 11. Missing IDs cannot be executed but are reported.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(new[] { "", "valid" },
                state.Succeeds, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 && state.Calls.SequenceEqual(new[] { "valid" }),
              "empty ID rejected");

        // 12. Whitespace IDs are also refused.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(new[] { " ", "ok" },
                state.Succeeds, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 && state.Calls.SequenceEqual(new[] { "ok" }),
              "whitespace ID rejected");

        // 13. An already cancelled batch must not touch the first snapshot.
        using var pre = new CancellationTokenSource();
        pre.Cancel();
        bool cancelled = false; state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "a" }, state.Succeeds, pre.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        RestoreAllSmokeCheck(cancelled && state.Calls.Count == 0, "pre-cancelled no-op");

        // 14. Cancellation between restores stops future changes.
        using var mid = new CancellationTokenSource();
        cancelled = false; state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "a", "b", "c" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    if (id == "a") mid.Cancel();
                    return Task.FromResult(true);
                }, mid.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        RestoreAllSmokeCheck(cancelled && state.Calls.SequenceEqual(new[] { "a" }),
              "cancel between entries");

        // 15. A delegate signalling cancellation propagates immediately.
        using var inside = new CancellationTokenSource();
        cancelled = false; state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "one", "two" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    inside.Cancel();
                    throw new OperationCanceledException(inside.Token);
                }, inside.Token);
        }
        catch (OperationCanceledException) { cancelled = true; }
        RestoreAllSmokeCheck(cancelled && state.Calls.SequenceEqual(new[] { "one" }),
              "active cancellation propagated");

        // 16. An unrelated OperationCanceledException is a per-item error,
        // so it must not abort independent remaining restores.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "unrelated", "good" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    if (id == "unrelated")
                        throw new OperationCanceledException("unrelated token");
                    return Task.FromResult(true);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 &&
              state.Calls.SequenceEqual(new[] { "unrelated", "good" }),
              "unrelated cancellation isolated");

        // 17. Both callback and input validation fail fast on null.
        state.Invalid = false;
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                Array.Empty<string>(), null!, CancellationToken.None);
        }
        catch (ArgumentNullException) { state.Invalid = true; }
        RestoreAllSmokeCheck(state.Invalid, "null callback refused");

        // 18. Null ID collection fails before calling any callback.
        state.Invalid = false; state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                null!, state.Succeeds, CancellationToken.None);
        }
        catch (ArgumentNullException) { state.Invalid = true; }
        RestoreAllSmokeCheck(state.Invalid && state.Calls.Count == 0, "null collection refused");
    }
}

