using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    public static string? TryGetTaskXmlPhase(string path)
    {
        TaskComSession? session = null;
        object? taskObj = null;
        try
        {
            session = TaskComSession.Open(path, out dynamic folder);
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            return task.Xml?.ToString();
        }
        catch (Exception ex) when (IsKnownAbsentTaskException(ex)) { return null; }
        finally
        {
            Release(taskObj);
            session?.Dispose();
        }
    }
}
