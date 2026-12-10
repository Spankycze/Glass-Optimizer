using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    // Synthetic test only: no production audio devices or journal touched.
    private static string RunAudioMutexCancellationSmoke()
    {
        using var mutex = new Mutex(false);
        if (!mutex.WaitOne(0))
            throw new InvalidOperationException("Audio mutex synthetic owner unavailable.");
        long cancelMs;
        try
        {
            using var cancel = new CancellationTokenSource();
            using var started = new ManualResetEventSlim(false);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            Task<bool> waiting = Task.Factory.StartNew(() =>
            {
                started.Set();
                try
                {
                    bool acquired = WaitForAudioMutex(mutex, cancel.Token,
                        TimeSpan.FromSeconds(5));
                    if (acquired) mutex.ReleaseMutex();
                    return false;
                }
                catch (OperationCanceledException) { return true; }
            }, CancellationToken.None, TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            if (!started.Wait(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Audio mutex waiter never started.");
            cancel.CancelAfter(80);
            if (!waiting.Wait(TimeSpan.FromSeconds(2)) || !waiting.Result)
                throw new InvalidOperationException("Audio mutex cancel request was ignored.");
            cancelMs = stopwatch.ElapsedMilliseconds;
            if (cancelMs > 1600)
                throw new InvalidOperationException("Audio mutex cancel took too long.");

            Task<bool> timeout = Task.Factory.StartNew(() =>
            {
                bool acquired = WaitForAudioMutex(mutex, CancellationToken.None,
                    TimeSpan.FromMilliseconds(60));
                if (acquired) mutex.ReleaseMutex();
                return !acquired;
            }, CancellationToken.None, TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            if (!timeout.Wait(TimeSpan.FromSeconds(3)) || !timeout.Result)
                throw new InvalidOperationException("Busy audio mutex timeout was ignored.");

            using var cancelledToken = new CancellationTokenSource();
            cancelledToken.Cancel();
            bool rejected = false;
            try { _ = WaitForAudioMutex(mutex, cancelledToken.Token, TimeSpan.Zero); }
            catch (OperationCanceledException) { rejected = true; }
            if (!rejected)
                throw new InvalidOperationException("Pre-cancelled audio mutex was acquired.");
        }
        finally { mutex.ReleaseMutex(); }

        if (!WaitForAudioMutex(mutex, CancellationToken.None, TimeSpan.Zero))
            throw new InvalidOperationException("Audio mutex did not become available.");
        mutex.ReleaseMutex();

        // AbandonedMutexException means ownership WAS transferred to this
        // thread. Never treat it as a failed acquisition without releasing.
        using var abandoned = new Mutex(false);
        using var ownerReady = new ManualResetEventSlim(false);
        var orphanOwner = new Thread(() =>
        {
            abandoned.WaitOne();
            ownerReady.Set();
            // Deliberately terminate without releasing this synthetic mutex.
        }) { IsBackground = true };
        orphanOwner.Start();
        if (!ownerReady.Wait(TimeSpan.FromSeconds(3)) ||
            !orphanOwner.Join(TimeSpan.FromSeconds(3)))
            throw new InvalidOperationException("Synthetic abandoned audio mutex owner stalled.");
        if (!WaitForAudioMutex(abandoned, CancellationToken.None, TimeSpan.FromSeconds(1)))
            throw new InvalidOperationException("Audio mutex abandonment was not recovered.");
        abandoned.ReleaseMutex();
        return $"audioMutexCancelMs={cancelMs} audioMutexTimeoutHonored=True " +
            "audioMutexReacquired=True audioMutexAbandonedRecovered=True";
    }
}
