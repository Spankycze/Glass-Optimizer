using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    public static void SetEnabledPhase(string path, bool enabled)
    {
        using var session = TaskComSession.Open(path, out dynamic folder);
        object? taskObj = null;
        try
        {
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            bool original = task.Enabled;
            if (original == enabled) return;
            bool ownWriteCompleted = false;
            try
            {
                task.Enabled = enabled;
                ownWriteCompleted = true;
                if ((bool)task.Enabled != enabled)
                    throw new InvalidOperationException("Task Scheduler nepotvrdil požadovaný stav.");
            }
            catch
            {
                _ = TryRestoreTaskStateAfterFailure(
                    ownWriteCompleted, original, enabled,
                    () => (bool)task.Enabled,
                    restore => task.Enabled = restore);
                throw;
            }
        }
        finally { Release(taskObj); }
    }
}
