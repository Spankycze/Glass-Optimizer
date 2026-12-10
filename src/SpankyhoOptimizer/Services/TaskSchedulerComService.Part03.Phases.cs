using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    public static IReadOnlyDictionary<string, TaskRuntimeState> GetRuntimeStatesPhase(IReadOnlyList<string> paths, CancellationToken token, ISet<string>? unreadablePaths, System.Collections.Generic.Dictionary<string, TaskRuntimeState> result, object? serviceObj, System.Collections.Generic.Dictionary<string, object> folders)
    {
        try
        {
            serviceObj = CreateScheduleService();
            dynamic service = serviceObj;
            service.Connect();

            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                object? taskObj = null;
                try
                {
                    int split = path.LastIndexOf('\\');
                    string folderPath = split <= 0 ? "\\" : path[..split];
                    string taskName = path[(split + 1)..];

                    if (!folders.TryGetValue(folderPath, out var folderObj))
                    {
                        folderObj = service.GetFolder(folderPath);
                        folders[folderPath] = folderObj;
                    }

                    dynamic folder = folderObj;
                    taskObj = folder.GetTask(taskName);
                    dynamic task = taskObj;

                    DateTime next = task.NextRunTime;
                    DateTime last = task.LastRunTime;
                    DateTime? nextUtc = next <= DateTime.MinValue.AddDays(1)
                        ? null
                        : next.ToUniversalTime();
                    DateTime? lastUtc = last <= DateTime.MinValue.AddDays(1)
                        ? null
                        : last.ToUniversalTime();
                    result[path] = new TaskRuntimeState(
                        (bool)task.Enabled,
                        Convert.ToInt32(task.State) == 4,
                        nextUtc,
                        lastUtc);
                }
                catch (System.IO.FileNotFoundException)
                {
                    // A missing optional Windows task is a normal inventory fact.
                }
                catch (System.IO.DirectoryNotFoundException)
                {
                    // A missing task folder is not a failed AI action.
                }
                catch (COMException ex) when (IsMissingTaskError(ex.HResult))
                {
                    // Only known Scheduler not-found HRESULTs mean absent.
                }
                catch (COMException)
                {
                    // E_ACCESSDENIED, malformed definitions and COM failures
                    // must NEVER be silently converted into "not installed".
                    if (unreadablePaths == null) throw;
                    unreadablePaths.Add(path);
                }
                finally
                {
                    Release(taskObj);
                }
            }

            return result;
        }
        finally
        {
            foreach (var folder in folders.Values) Release(folder);
            Release(serviceObj);
        }
    }
}
