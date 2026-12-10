using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{
    public static string[] SetEnabledBatch(IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token)
    {
        var (nativeHandled, nativeResult, approved) = SetEnabledBatchNativePhase(changes, token);
        if (nativeHandled) return nativeResult;
        return SetEnabledBatchManagedPhase(approved, token);
    }

    public static IReadOnlyList<TaskInfo> GetAll(CancellationToken token, bool includeStartupTrigger = true)
    {
        long walkStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        // The native COM walk reads the same tree through typed vtable slots and
        // batched enumerators. It reports no verdict on any unreadable task, so a
        // fallback still produces the complete list instead of a shorter one.
        if (RustNativeCore.TryReadTaskInventory(includeStartupTrigger, token, out RustNativeCore.TaskInventoryRow[] nativeRows))
        {
            var native = new List<TaskInfo>(nativeRows.Length);
            foreach (RustNativeCore.TaskInventoryRow row in nativeRows)
            {
                int slash = row.Path.LastIndexOf('\\');
                string name = slash >= 0 && slash + 1 < row.Path.Length
                    ? row.Path[(slash + 1)..]
                    : row.Path;
                native.Add(new TaskInfo(
                    row.Path, name, row.Enabled, row.StartupTrigger,
                    row.RawCommand is null ? null : DecodeCommand(row.RawCommand)));
            }
            native.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
            double nativeMs = System.Diagnostics.Stopwatch.GetElapsedTime(walkStarted).TotalMilliseconds;
            return native.ToArray();
        }
        token.ThrowIfCancellationRequested();
        object? serviceObj = null;
        object? rootObj = null;
        try
        {
            serviceObj = CreateScheduleService();
            dynamic service = serviceObj;
            service.Connect();
            rootObj = service.GetFolder("\\");
            var result = new List<TaskInfo>(512);
            walkStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            long xmlTicks = 0;
            int xmlReads = 0;
            WalkFolder(rootObj, result, token, includeStartupTrigger, ref xmlTicks, ref xmlReads);
            double walkMs = System.Diagnostics.Stopwatch.GetElapsedTime(walkStarted).TotalMilliseconds;
            double xmlMs = xmlTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
            // Publish a compact, fixed-size snapshot; the service can reuse this
            // same array for memory cache and persistent serialization.
            return result.ToArray();
        }
        finally
        {
            Release(rootObj);
            Release(serviceObj);
        }
    }

    private static void WalkFolder(object folderObj, List<TaskInfo> result, CancellationToken token,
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

    private static string? TryExtractCommand(string xml)
    {
        int start = xml.IndexOf("<Command>", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return null;
        start += 9;
        int end = xml.IndexOf("</Command>", start, StringComparison.OrdinalIgnoreCase);
        if (end <= start) return null;
        return DecodeCommand(xml[start..end]);
    }

    // The native walk hands over the raw <Command> body so this stays the only
    // place that decodes and expands a scheduled executable.
    private static string? DecodeCommand(string raw)
    {
        string decoded = System.Net.WebUtility.HtmlDecode(raw).Trim();
        return decoded.Length == 0 ? null : Environment.ExpandEnvironmentVariables(decoded);
    }

    private static void Release(object? value)
    {
        if (value != null && Marshal.IsComObject(value))
            Marshal.FinalReleaseComObject(value);
    }
}
