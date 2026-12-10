using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{
    private static async Task RestoreAttemptedChangesAsync(
        StorageOptimizationSnapshot before, bool trimAttempted,
        bool lastAccessAttempted, bool taskAttempted)
    {
        var plan = PlanRestore(before, trimAttempted, lastAccessAttempted, taskAttempted);
        if (plan.TrimDisableDeleteNotify is null &&
            plan.LastAccessMode is null && plan.ScheduledOptimize is null)
            return;

        using var rollbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await ExecuteRestorePlanAsync(
            plan,
            (enabled, token) => new TaskSchedulerService().SetEnabledAsync(ScheduledDefrag, enabled, token),
            (value, token) => RequireFsutilAsync($"behavior set disablelastaccess {value}", token),
            (value, token) => RequireFsutilAsync($"behavior set DisableDeleteNotify {value}", token),
            token => ReadAsync(token, forceRefresh: true),
            rollbackTimeout.Token).ConfigureAwait(false);
    }


    // Fault injection into the actual production rollback executor: all
    // operations below are delegates in memory, no storage settings touched.
    internal static async Task<string> RunRollbackFaultInjectionSmokeAsync()
    {
        var original = new StorageOptimizationSnapshot(false, 2, "", null, "", false, "");
        var plan = PlanRestore(original, true, true, true);
        var invoked = new List<string>();
        Task RestoreTask(bool value, CancellationToken _) {
            invoked.Add("task:" + value);
            return Task.CompletedTask;
        }
        Task RestoreLast(int value, CancellationToken _) {
            invoked.Add("last:" + value);
            return Task.CompletedTask;
        }
        Task RestoreTrim(int value, CancellationToken _) {
            invoked.Add("trim:" + value);
            return Task.CompletedTask;
        }
        Task<StorageOptimizationSnapshot> Read(CancellationToken _) {
            invoked.Add("read");
            return Task.FromResult(original);
        }
        static void Verify(List<string> actual, string expected)
        {
            if (string.Join(",", actual) != expected)
                throw new InvalidOperationException("Rollback fault-injection order mismatch: " +
                    string.Join(",", actual));
        }

        await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
            Read, CancellationToken.None).ConfigureAwait(false);
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        async Task FailedTask(bool value, CancellationToken ct) {
            await RestoreTask(value, ct).ConfigureAwait(false);
            throw new InvalidOperationException("Injected task write failure.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, FailedTask, RestoreLast, RestoreTrim,
                Read, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected task write failure went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("Scheduled Optimize", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        Task<StorageOptimizationSnapshot> WrongRead(CancellationToken _) {
            invoked.Add("read");
            return Task.FromResult(original with { LastAccessMode = 3 });
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
                WrongRead, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected readback mismatch went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("Last Access", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        Task<StorageOptimizationSnapshot> FailedRead(CancellationToken _) {
            invoked.Add("read");
            throw new InvalidOperationException("Injected readback unavailable.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, RestoreTask, RestoreLast, RestoreTrim,
                FailedRead, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected readback failure went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].Message.Contains("read-back", StringComparison.Ordinal)) { }
        Verify(invoked, "task:False,last:2,trim:1,read");

        invoked.Clear();
        async Task CancelledTask(bool value, CancellationToken ct) {
            await RestoreTask(value, ct).ConfigureAwait(false);
            throw new OperationCanceledException("Injected cancelled task operation.");
        }
        try
        {
            await ExecuteRestorePlanAsync(plan, CancelledTask, RestoreLast, RestoreTrim,
                Read, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("Injected cancellation went unnoticed.");
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1 &&
            ex.InnerExceptions[0].InnerException is OperationCanceledException) { }
        Verify(invoked, "task:False,last:2,trim:1,read");
        return "STORAGE_ROLLBACK_FAULT_INJECTION_OK cases=5 commands=mocked readback=mocked";
    }


}
