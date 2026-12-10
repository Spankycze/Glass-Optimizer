using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class OperationCoordinator
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);

    public static async Task<T> RunExclusiveAsync<T>(string key, Func<CancellationToken, Task<T>> work,
        TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gate = Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // The budget covers both waiting in the queue AND the work itself.
        // Otherwise a queued request could wait indefinitely behind a stalled
        // tweak, GPU download or power-plan mutation.
        timeoutCts.CancelAfter(timeout);
        var started = DateTime.UtcNow;
        string id = ErrorService.NewCorrelationId();
        bool acquired = false;
        using var activity = DiagnosticsTelemetry.Start("operation.exclusive", ("key", key), ("id", id));
        try
        {
            await gate.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            acquired = true;
            LogService.Info($"OP {key} START id={id}");
            var result = await work(timeoutCts.Token).ConfigureAwait(false);
            LogService.Info($"OP {key} OK id={id} ms={(DateTime.UtcNow - started).TotalMilliseconds:0}");
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Navigation and user cancellation are expected outcomes, not
            // operational errors; preserve cancellation for the caller.
            LogService.Info($"OP {key} CANCELED id={id} ms={(DateTime.UtcNow - started).TotalMilliseconds:0}");
            throw;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            var ex = new TimeoutException($"Operace {key} překročila limit {timeout.TotalSeconds:0}s.");
            LogService.Error($"OP {key} TIMEOUT id={id}", ex);
            throw ex;
        }
        catch (Exception ex)
        {
            LogService.Error($"OP {key} FAIL id={id}", ex);
            throw;
        }
        finally
        {
            DiagnosticsTelemetry.RecordDuration("operation.exclusive",
                (DateTime.UtcNow - started).TotalMilliseconds, ("key", key));
            if (acquired) gate.Release();
        }
    }

    // A multi-step UI workflow must keep the same gate through measurement,
    // mutations and recovery. Awaiting acquisition does not move its UI work
    // into a thread-pool callback, unlike RunExclusiveAsync.
    internal static async Task<IDisposable> AcquireExclusiveAsync(string key, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gate = Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(timeout, cancellationToken).ConfigureAwait(false))
            throw new TimeoutException($"Čekání na operaci {key} překročilo limit {timeout.TotalSeconds:0}s.");
        return new GateLease(gate);
    }

    private sealed class GateLease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }

    internal static async Task<string> RunQueueDeadlineSmokeAsync()
    {
        string key = "operation-queue-smoke-" + Guid.NewGuid().ToString("N");
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int waitingWorkRuns = 0;
        Task<int> first = RunExclusiveAsync(key, async token =>
        {
            entered.TrySetResult(true);
            await release.Task.WaitAsync(token).ConfigureAwait(false);
            return 1;
        }, TimeSpan.FromSeconds(4));
        Task<int>? second = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            second = RunExclusiveAsync(key, token =>
            {
                Interlocked.Increment(ref waitingWorkRuns);
                return Task.FromResult(2);
            }, TimeSpan.FromMilliseconds(120));
            using var deadline = new System.Threading.CancellationTokenSource();
            var finished = await Task.WhenAny(second, Task.Delay(450, deadline.Token)).ConfigureAwait(false);
            deadline.Cancel();
            if (!ReferenceEquals(finished, second))
                throw new InvalidOperationException("Queued operation ignored its 120ms deadline.");
            bool timedOut = false;
            try { _ = await second.ConfigureAwait(false); }
            catch (TimeoutException) { timedOut = true; }
            if (!timedOut || Volatile.Read(ref waitingWorkRuns) != 0)
                throw new InvalidOperationException("Queued operation executed after timing out.");
        }
        finally
        {
            release.TrySetResult(true);
            await first.ConfigureAwait(false);
            if (second != null)
            {
                try { await second.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException) { }
            }
        }
        return await RunQueueDeadlineSmokeAsyncPhase(key, waitingWorkRuns);
    }

    public static Task RunExclusiveAsync(string key, Func<CancellationToken, Task> work,
        TimeSpan timeout, CancellationToken cancellationToken = default) =>
        RunExclusiveAsync<object?>(key, async token => { await work(token).ConfigureAwait(false); return null; }, timeout, cancellationToken);
}