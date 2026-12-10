using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class OperationCoordinator
{

    internal static async Task<string> RunQueueDeadlineSmokeAsyncPhase(string key, int waitingWorkRuns)
    {
        int next = await RunExclusiveAsync(key, _ => Task.FromResult(3),
            TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (next != 3 || Volatile.Read(ref waitingWorkRuns) != 0)
            throw new InvalidOperationException("Timed-out waiter corrupted the semaphore release count.");

        var enteredAgain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAgain = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task holdAgain = RunExclusiveAsync(key, async token =>
        {
            enteredAgain.TrySetResult(true);
            await releaseAgain.Task.WaitAsync(token).ConfigureAwait(false);
        }, TimeSpan.FromSeconds(4));
        int cancelledWorkRuns = 0;
        try
        {
            await enteredAgain.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            using var cancel = new CancellationTokenSource();
            Task waiter = RunExclusiveAsync(key, _ =>
            {
                Interlocked.Increment(ref cancelledWorkRuns);
                return Task.CompletedTask;
            }, TimeSpan.FromSeconds(2), cancel.Token);
            cancel.Cancel();
            bool cancelled = false;
            try { await waiter.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
            catch (OperationCanceledException) { cancelled = true; }
            if (!cancelled || Volatile.Read(ref cancelledWorkRuns) != 0)
                throw new InvalidOperationException("Cancelled queued operation ran or lost cancellation.");
        }
        finally
        {
            releaseAgain.TrySetResult(true);
            await holdAgain.ConfigureAwait(false);
        }
        int afterCancel = await RunExclusiveAsync(key, _ => Task.FromResult(4),
            TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        if (afterCancel != 4)
            throw new InvalidOperationException("Cancelled waiter corrupted the semaphore.");

        return "OPERATION_QUEUE_DEADLINE_SMOKE_OK queuedTimeout=true staleWorkBlocked=true gateReleased=true externalCancel=true";
    }
}
