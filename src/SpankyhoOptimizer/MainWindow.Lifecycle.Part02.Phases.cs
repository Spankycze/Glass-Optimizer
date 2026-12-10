using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async System.Threading.Tasks.Task RunIdleCacheTrimLoopAsyncPhase(System.Threading.CancellationToken token, TimeSpan idleThreshold)
    {
        TimeSpan postTrimInterval = TimeSpan.FromMinutes(1);
        while (!token.IsCancellationRequested)
        {
            TimeSpan idleFor = DateTime.UtcNow - _lastNavigationUtc;
            TimeSpan wait = idleFor >= idleThreshold
                ? postTrimInterval
                : idleThreshold - idleFor;

            if (wait < TimeSpan.FromSeconds(1))
                wait = TimeSpan.FromSeconds(1);

            try
            {
                await System.Threading.Tasks.Task.Delay(wait, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break; // Expected normal shutdown, not an async error.
            }
            if (token.IsCancellationRequested) break;

            // Navigation may have happened while the delay was in flight. Re-check off the
            // UI thread and only enqueue work when the user has actually been idle long enough.
            if (DateTime.UtcNow - _lastNavigationUtc < idleThreshold)
                continue;

            if (!TryReserveIdleTrimDispatch())
                continue;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    try
                    {
                        if (!token.IsCancellationRequested && !_windowLifetimeCts.IsCancellationRequested)
                            RunIdleCacheTrimOnce();
                    }
                    finally
                    {
                        ReleaseIdleTrimDispatch();
                    }
                }))
                ReleaseIdleTrimDispatch();
        }
    }
}
