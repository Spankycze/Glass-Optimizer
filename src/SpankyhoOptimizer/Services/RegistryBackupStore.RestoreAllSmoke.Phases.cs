using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    private static void RestoreAllSmokeCheck(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException("RESTORE_ALL_SMOKE_FAIL: " + scenario);
    }

    private sealed class RestoreAllSmokeState
    {
        internal List<string> Calls { get; set; } = new();
        internal List<Exception> Errors { get; set; } = new();
        internal bool Invalid { get; set; }
        internal Func<string, CancellationToken, Task<bool>> Succeeds { get; set; } = null!;
    }

    private static RestoreAllSmokeState CreateRestoreAllSmokeState()
    {
        var state = new RestoreAllSmokeState();
        state.Succeeds = (id, ct) =>
        {
            RestoreAllSmokeCheck(!ct.IsCancellationRequested, "restore cancellation token");
            state.Calls.Add(id);
            return Task.FromResult(true);
        };
        return state;
    }

    private static async Task RunRestoreAllCasesAsync(RestoreAllSmokeState state)
    {
        // 1. An empty backup set is a successful no-op.
        RestoreAllSmokeCheck(await ExecuteRestoreAllTransactionAsync(
            Array.Empty<string>(), state.Succeeds, CancellationToken.None) == 0 &&
            state.Calls.Count == 0, "empty backup set");

        // 2. Normal batch visits every original ID in the original order.
        RestoreAllSmokeCheck(await ExecuteRestoreAllTransactionAsync(
            new[] { "first", "second", "third" }, state.Succeeds, CancellationToken.None) == 3 &&
            state.Calls.SequenceEqual(new[] { "first", "second", "third" }),
            "all entries and ordering");

        // 3. False (missing backup) must be surfaced, never reported success.
        state.Errors = new List<Exception>();
        state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "missing" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    return Task.FromResult(false);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 && state.Calls.SequenceEqual(new[] { "missing" }) &&
            state.Errors[0].ToString().Contains("missing"), "missing snapshot reports failure");

        // 4. A first failure does not prevent subsequent independent restores.
        state.Calls.Clear(); state.Errors.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "fail", "pass" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    if (id == "fail") throw new IOException("injected I/O");
                    return Task.FromResult(true);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 &&
            state.Calls.SequenceEqual(new[] { "fail", "pass" }), "continue after first failure");

        // 5. Last failure still causes total batch result to be non-success.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(
                new[] { "pass", "fail" }, (id, ct) =>
                {
                    state.Calls.Add(id);
                    if (id == "fail") throw new IOException("last item");
                    return Task.FromResult(true);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 1 &&
              state.Calls.SequenceEqual(new[] { "pass", "fail" }), "last failure surfaced");

        // 6. Several state.Errors are aggregated, not just the first.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(new[] { "a", "b", "c" },
                (id, ct) =>
                {
                    state.Calls.Add(id);
                    throw new IOException("fault " + id);
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 3 && state.Calls.SequenceEqual(new[] { "a", "b", "c" }),
              "all independent failures aggregated");

        // 7. Root failure causes are preserved for each failed ID.
        RestoreAllSmokeCheck(state.Errors[0].InnerException is IOException &&
              state.Errors[1].InnerException is IOException &&
              state.Errors[2].ToString().Contains('c'), "root cause retained");

        // 8. Mixed failure types are both visible.
        state.Errors.Clear(); state.Calls.Clear();
        try
        {
            await ExecuteRestoreAllTransactionAsync(new[] { "access", "data" },
                (id, ct) =>
                {
                    state.Calls.Add(id);
                    if (id == "access")
                        throw new UnauthorizedAccessException("denied");
                    throw new InvalidDataException("invalid original");
                }, CancellationToken.None);
        }
        catch (AggregateException ex) { state.Errors.AddRange(ex.InnerExceptions); }
        RestoreAllSmokeCheck(state.Errors.Count == 2 &&
              state.Errors[0].InnerException is UnauthorizedAccessException &&
              state.Errors[1].InnerException is InvalidDataException, "mixed causes");
    }
}

