using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{

    private static (Task<bool> Owner, long TimeoutWaitMs) RunBridgeMutexOwnerTimeoutPhaseAsync(string name, ManualResetEventSlim ownerEntered, ManualResetEventSlim ownerRelease, CancellationTokenSource cancellation)
    {
        Task<bool> owner = RunOnBridgeThread(() =>
        {
            using var mutex = new Mutex(false, name);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3)))
                throw new TimeoutException("Synthetic bridge lock owner could not start.");
            try
            {
                ownerEntered.Set();
                return ownerRelease.Wait(TimeSpan.FromSeconds(4));
            }
            finally { mutex.ReleaseMutex(); }
        });
            if (!ownerEntered.Wait(TimeSpan.FromSeconds(3)))
                throw new TimeoutException("Synthetic bridge mutex owner did not start.");
            // A timed-out replacement must report a failed startup rather
            // than a graceful cancellation: only failure triggers the
            // scheduled SYSTEM bridge's RestartOnFailure recovery policy.
            long timeoutWaitMs = -1;
            Task<bool> timeoutProbe = RunOnBridgeThread(() =>
            {
                using var mutex = new Mutex(false, name);
                var stopwatch = Stopwatch.StartNew();
                bool acquired = TryAcquireOwnerMutex(mutex, CancellationToken.None,
                    TimeSpan.FromMilliseconds(150), out bool cancelled);
                timeoutWaitMs = stopwatch.ElapsedMilliseconds;
                if (acquired) mutex.ReleaseMutex();
                return !acquired && !cancelled;
            });
            if (!timeoutProbe.GetAwaiter().GetResult() || timeoutWaitMs < 100)
                throw new InvalidOperationException(
                    $"Synthetic writer contention did not produce a real mutex timeout: {timeoutWaitMs}ms.");
            using (var cancelledAlready = new CancellationTokenSource())
            {
                cancelledAlready.Cancel();
                using var testMutex = new Mutex(false, name);
                bool unexpected = TryAcquireOwnerMutex(testMutex, cancelledAlready.Token,
                    TimeSpan.FromSeconds(1), out bool cancelled);
                if (unexpected || !cancelled)
                    throw new InvalidOperationException(
                        "Already-cancelled bridge incorrectly acquired a mutex.");
            }
        return (owner, timeoutWaitMs);
    }

    private static string RunBridgeMutexWaiterPhaseAsync(string name, ManualResetEventSlim ownerEntered, ManualResetEventSlim ownerRelease, ManualResetEventSlim waiterStarted, CancellationTokenSource cancellation, Task<bool> owner, long timeoutWaitMs)
    {
            long waitMs = -1;
            Task<bool> waiter = RunOnBridgeThread(() =>
            {
                using var mutex = new Mutex(false, name);
                waiterStarted.Set();
                var stopwatch = Stopwatch.StartNew();
                bool acquired = TryAcquireOwnerMutex(mutex, cancellation.Token,
                    TimeSpan.FromSeconds(5), out bool cancelled);
                stopwatch.Stop();
                waitMs = stopwatch.ElapsedMilliseconds;
                if (acquired) mutex.ReleaseMutex();
                return !acquired && cancelled;
            });
            if (!waiterStarted.Wait(TimeSpan.FromSeconds(3)))
                throw new TimeoutException("Synthetic bridge mutex waiter did not start.");
            Thread.Sleep(100); // Prove cancellation interrupts an active wait.
            cancellation.Cancel();
            if (!waiter.Wait(TimeSpan.FromSeconds(2)) ||
                !waiter.GetAwaiter().GetResult() || waitMs > 1500)
                throw new InvalidOperationException(
                    $"Bridge mutex contention cancellation did not wake promptly: {waitMs}ms.");
            // Confirm cancellation did not accidentally claim the lock.
            using (var contender = new Mutex(false, name))
            {
                if (contender.WaitOne(0))
                {
                    contender.ReleaseMutex();
                    throw new InvalidOperationException(
                        "Cancelled mutex contender stole bridge writer ownership.");
                }
            }
            ownerRelease.Set();
            if (!owner.GetAwaiter().GetResult())
                throw new InvalidOperationException("Synthetic lock owner failed to stop.");
            bool reacquired = RunOnBridgeThread(() =>
            {
                using var mutex = new Mutex(false, name);
                bool owns = TryAcquireOwnerMutex(mutex, CancellationToken.None,
                    TimeSpan.FromSeconds(2), out bool cancelled);
                if (owns) mutex.ReleaseMutex();
                return owns && !cancelled;
            }).GetAwaiter().GetResult();
            if (!reacquired)
                throw new InvalidOperationException("Bridge lock not released after handoff.");
            return $"HARDWARE_BRIDGE_MUTEX_CANCEL_OK waitMs={waitMs} timeoutWaitMs={timeoutWaitMs} " +
                "cancelled=true timedOutStartupFailed=true writerRetainedLock=true reacquired=true protectedWrites=0 sensors=0";
    }
}

