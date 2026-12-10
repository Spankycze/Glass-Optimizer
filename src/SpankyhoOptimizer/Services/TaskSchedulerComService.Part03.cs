using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{
    // No Schedule.Service connections: compiled safe policy regression.
    internal static bool RunTaskMissingVsUnreadable190Smoke()
    {
        int released = 0, deletes = 0;
        object existing = new();
        if (DeleteRegisteredTaskIfPresent(
                () => throw new System.IO.FileNotFoundException("synthetic absent task"),
                () => deletes++, _ => released++) ||
            deletes != 0 || released != 0)
            return false;
        bool denied = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => throw new UnauthorizedAccessException("synthetic task ACL denial"),
                () => deletes++, _ => released++);
        }
        catch (UnauthorizedAccessException) { denied = true; }
        if (!denied || deletes != 0 || released != 0)
            return false;
        if (!DeleteRegisteredTaskIfPresent(
                () => existing, () => deletes++, _ => released++) ||
            deletes != 1 || released != 1)
            return false;
        // The inventory read and the destructive decision use deliberately different
        // sets, and this is the place that pins the split down: the generic
        // ERROR_NOT_FOUND / SCHED_E_TASK_NOT_FOUND answers may only drop a row from the
        // inventory, never authorize a removal. Access denied stays outside both.
        const int errorNotFound = unchecked((int)0x80070490);      // ERROR_NOT_FOUND
        const int schedTaskNotFound = unchecked((int)0x80041325);  // SCHED_E_TASK_NOT_FOUND
        const int accessDenied = unchecked((int)0x80070005);
        // CA2201: the COMException objects below are never raised at a caller - they are
        // the synthetic scheduler answer this compiled check classifies, exactly like the
        // UnauthorizedAccessException cases above.
#pragma warning disable CA2201
        if (!IsMissingTaskError(errorNotFound) || !IsMissingTaskError(schedTaskNotFound) ||
            IsProvablyAbsentTaskError(errorNotFound) ||
            IsProvablyAbsentTaskError(schedTaskNotFound) ||
            IsProvablyAbsentTaskError(accessDenied) ||
            IsKnownAbsentTaskException(new COMException(null, errorNotFound)) ||
            IsKnownAbsentTaskException(new COMException(null, schedTaskNotFound)))
            return false;
        // A refusal the delete path cannot prove must surface both from the lookup and
        // from the removal itself, and must never read as "already gone".
        bool lookupRefused = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => throw new COMException("synthetic generic not-found", errorNotFound),
                () => deletes++, _ => released++);
        }
        catch (COMException) { lookupRefused = true; }
        bool deleteRefused = false;
        try
        {
            _ = DeleteRegisteredTaskIfPresent(
                () => new object(),
                () => throw new COMException("synthetic generic not-found", errorNotFound),
                _ => released++);
        }
        catch (COMException) { deleteRefused = true; }
#pragma warning restore CA2201
        if (!lookupRefused || !deleteRefused || deletes != 1 || released != 2)
            return false;
        // Real COM HRESULT classification is separately tested with
        // synthetic COMException objects in CoreTests, not in Release code.
        return !IsMissingTaskError(accessDenied) &&
               IsMissingTaskError(unchecked((int)0x8004130F)) &&
               IsKnownAbsentTaskException(new System.IO.FileNotFoundException()) &&
               !IsKnownAbsentTaskException(new UnauthorizedAccessException());
    }

    // Measured on 254 live tasks: the scheduler reports "no run" as the OLE epoch
    // zero and the COM binder turned that into 1899-12-30 local, which the managed
    // reader published as a real date. `FromOADate` reproduces every value the
    // binder produced, so the same threshold is applied after the conversion
    // instead of trying to express it as an OLE date the calendar cannot hold.
    private static DateTime? NativeRunTimeUtc(double date)
    {
        DateTime converted;
        try
        {
            converted = DateTime.FromOADate(date);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Below the OLE epoch the binder handed the reader a clamped date,
            // which the managed rule already reported as "no run".
            return null;
        }
        return converted <= DateTime.MinValue.AddDays(1) ? null : converted.ToUniversalTime();
    }

    // One scheduler connection answers the whole batch, and each property arrives
    // through a vtable slot instead of a binder lookup. A row is usable only when it
    // succeeded or carries an absence the managed reader ignores too; any other
    // refusal leaves the read to the COM path so callers see the same exception.
    private static bool TryNativeRuntimeStates(
        IReadOnlyList<string> paths,
        Dictionary<string, TaskRuntimeState> result)
    {
        var batch = RustNativeCore.TryGetTaskRuntimeBatch(paths);
        if (batch is null || batch.Count != paths.Count) return false;
        foreach ((int status, bool enabled, bool running, double next, double last) row in batch)
        {
            // Not every refusal is an absence. A path the scheduler rejects as
            // ERROR_INVALID_NAME (`0x8007007B`, e.g. a trailing backslash) is neither a
            // not-found code nor a proof that the task is missing, so it stays outside
            // the read set and discards the whole batch here; the live COM reader below
            // then answers per name. That is the intended behaviour, not a hole: the
            // batch only wins when every row is a success or a known absence.
            if (row.status != 0 && !IsMissingTaskError(row.status)) return false;
        }
        for (int index = 0; index < batch.Count; index++)
        {
            (int status, bool enabled, bool running, double next, double last) = batch[index];
            // A known absence is simply not published, exactly like the FileNotFoundException
            // and DirectoryNotFoundException branches in the COM loop below.
            if (status != 0) continue;
            result[paths[index]] = new TaskRuntimeState(
                enabled, running, NativeRunTimeUtc(next), NativeRunTimeUtc(last));
        }
        return true;
    }

    // A single name still uses the batched reader: it needs one folder lookup and no
    // dispatch per property, and an unreadable task falls back unchanged.
    private static bool TryNativeRuntimeState(string path, out TaskRuntimeState state)
    {
        state = default;
        var batch = RustNativeCore.TryGetTaskRuntimeBatch(new[] { path });
        if (batch is not { Count: 1 } || batch[0].Status != 0) return false;
        (int _, bool enabled, bool running, double next, double last) = batch[0];
        state = new TaskRuntimeState(
            enabled, running, NativeRunTimeUtc(next), NativeRunTimeUtc(last));
        return true;
    }

    public static IReadOnlyDictionary<string, TaskRuntimeState> GetRuntimeStates(
        IReadOnlyList<string> paths,
        CancellationToken token,
        ISet<string>? unreadablePaths = null)
    {
        var result = new Dictionary<string, TaskRuntimeState>(StringComparer.OrdinalIgnoreCase);
        token.ThrowIfCancellationRequested();
        if (TryNativeRuntimeStates(paths, result)) return result;
        object? serviceObj = null;
        var folders = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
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

    public static TaskRuntimeState GetRuntimeState(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryNativeRuntimeState(path, out TaskRuntimeState native)) return native;
        using var session = TaskComSession.Open(path, out dynamic folder);
        object? taskObj = null;
        try
        {
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            DateTime next = task.NextRunTime;
            DateTime last = task.LastRunTime;
            DateTime? nextUtc = next <= DateTime.MinValue.AddDays(1) ? null : next.ToUniversalTime();
            DateTime? lastUtc = last <= DateTime.MinValue.AddDays(1) ? null : last.ToUniversalTime();
            return new TaskRuntimeState(
                (bool)task.Enabled,
                Convert.ToInt32(task.State) == 4,
                nextUtc,
                lastUtc);
        }
        finally { Release(taskObj); }
    }

    public static bool GetEnabled(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The scheduler answers Enabled without a session, an apartment or a
        // binder lookup per property. An absent or unreadable task falls through
        // so the COM path below still raises the error the callers expect.
        if (RustNativeCore.TryGetTaskState(path, out bool registered, out bool enabled) && registered)
            return enabled;
        using var session = TaskComSession.Open(path, out dynamic folder);
        object? taskObj = null;
        try
        {
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            return (bool)task.Enabled;
        }
        finally { Release(taskObj); }
    }

    public static bool IsRunning(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryNativeRuntimeState(path, out TaskRuntimeState native)) return native.Running;
        using var session = TaskComSession.Open(path, out dynamic folder);
        object? taskObj = null;
        try
        {
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            return Convert.ToInt32(task.State) == 4;
        }
        finally { Release(taskObj); }
    }
}
