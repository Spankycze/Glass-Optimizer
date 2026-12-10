using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    internal static void RunRegisteredTaskIfAuthorizedPhase(Func<object> lookupTask, Func<object, string?> readTaskXml, Action<string?> validateTaskXml, Func<object, object?> runTask, Action<object> releaseObject, CancellationToken token, object? task, object? running)
    {
        try
        {
            task = lookupTask() ?? throw new InvalidOperationException(
                "Task Scheduler vrátil prázdný objekt naplánované úlohy.");
            token.ThrowIfCancellationRequested();
            validateTaskXml(readTaskXml(task));
            token.ThrowIfCancellationRequested();
            running = runTask(task) ?? throw new InvalidOperationException(
                "Task Scheduler nepotvrdil spuštění naplánované úlohy.");
        }
        finally
        {
            if (running is not null && !ReferenceEquals(running, task))
            {
                try { releaseObject(running); }
                finally { if (task is not null) releaseObject(task); }
            }
            else if (task is not null)
            {
                releaseObject(task);
            }
        }
    }
}
