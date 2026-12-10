using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ProcessRunner
{

    internal static async Task<string> RunProcessQueueDeadlineSmokeAsyncPhase(int acquired)
    {
        try
        {
            for (int i = 0; i < ProcessConcurrency; i++)
            {
                if (!await ProcessGate.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
                    throw new InvalidOperationException("Could not reserve all synthetic process slots.");
                acquired++;
            }

            using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            Task<ProcessResult> pending = RunAsync(
                "__spanky_process_queue_never_launch__.exe", "",
                TimeSpan.FromMilliseconds(120), watchdog.Token);

            bool deadlineEnforced = false;
            try
            {
                await pending.WaitAsync(TimeSpan.FromMilliseconds(550)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // WaitAsync can time out before the underlying call, so check
                // that the call itself is finished rather than accepting it.
                if (pending.IsCompleted)
                {
                    try { await pending.ConfigureAwait(false); }
                    catch (TimeoutException) { deadlineEnforced = true; }
                }
            }
            if (!deadlineEnforced)
            {
                watchdog.Cancel();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                throw new InvalidOperationException("Process queue ignored the caller's 120ms timeout.");
            }

            using var cancellation = new CancellationTokenSource();
            Task<ProcessResult> cancelled = RunAsync(
                "__spanky_process_queue_never_launch__.exe", "",
                TimeSpan.FromSeconds(5), cancellation.Token);
            cancellation.Cancel();
            bool cancelledObserved = false;
            try { await cancelled.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
            catch (OperationCanceledException) { cancelledObserved = true; }
            if (!cancelledObserved)
                throw new InvalidOperationException("Process queue failed to respect caller cancellation.");
        }
        finally
        {
            if (acquired > 0) ProcessGate.Release(acquired);
        }
        if (ProcessGate.CurrentCount != ProcessConcurrency)
            throw new InvalidOperationException("Timed-out process waiter corrupted the concurrency gate.");
        return $"PROCESS_QUEUE_DEADLINE_SMOKE_OK permits={ProcessConcurrency} timedOut=true externalCancel=true childProcesses=0";
    }
}
