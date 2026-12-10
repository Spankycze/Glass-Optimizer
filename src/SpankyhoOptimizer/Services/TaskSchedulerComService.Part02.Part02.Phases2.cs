using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    private static void WalkFolderPhase(object folderObj, List<TaskInfo> result, CancellationToken token,
        bool includeStartupTrigger, ref long xmlTicks, ref int xmlReads)
    {
        token.ThrowIfCancellationRequested();
        dynamic folder = folderObj;
        object? tasksObj = null;
        object? foldersObj = null;
        try
        {
            tasksObj = folder.GetTasks(TaskEnumHidden);
            dynamic tasks = tasksObj;
            int taskCount = tasks.Count;
            for (int i = 1; i <= taskCount; i++)
            {
                token.ThrowIfCancellationRequested();
                object? taskObj = null;
                try
                {
                    taskObj = tasks.Item(i);
                    dynamic task = taskObj;
                    // COM returns BSTR for Path. Avoid an extra dynamic ToString dispatch
                    // on every task in this hot enumeration loop.
                    string path = (string?)task.Path ?? string.Empty;
                    bool enabled = task.Enabled;
                    if (path.Length != 0)
                    {
                        int slash = path.LastIndexOf('\\');
                        string name = slash >= 0 && slash + 1 < path.Length ? path[(slash + 1)..] : path;
                        bool startupTrigger = false;
                        string? executable = null;
                        if (includeStartupTrigger)
                        {
                            long xmlStart = System.Diagnostics.Stopwatch.GetTimestamp();
                            // Xml is already a COM BSTR/string; do not invoke ToString dynamically.
                            string xml = (string?)task.Xml ?? string.Empty;
                            xmlTicks += System.Diagnostics.Stopwatch.GetTimestamp() - xmlStart;
                            xmlReads++;
                            startupTrigger = xml.Contains("<BootTrigger", StringComparison.OrdinalIgnoreCase) ||
                                             xml.Contains("<LogonTrigger", StringComparison.OrdinalIgnoreCase);
                            if (startupTrigger)
                                executable = TryExtractCommand(xml);
                        }
                        result.Add(new TaskInfo(path, name, enabled, startupTrigger, executable));
                    }
                }
                finally { Release(taskObj); }
            }
            foldersObj = folder.GetFolders(0);
            dynamic folders = foldersObj;
            int folderCount = folders.Count;
            for (int i = 1; i <= folderCount; i++)
            {
                token.ThrowIfCancellationRequested();
                object? childObj = null;
                try
                {
                    childObj = folders.Item(i);
                    WalkFolder(childObj, result, token, includeStartupTrigger, ref xmlTicks, ref xmlReads);
                }
                finally { Release(childObj); }
            }
        }
        finally
        {
            Release(tasksObj);
            Release(foldersObj);
        }
    }
}

