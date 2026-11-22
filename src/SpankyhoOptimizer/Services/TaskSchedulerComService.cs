using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal readonly record struct TaskRuntimeState(
    bool Enabled,
    bool Running,
    DateTime? NextRunUtc,
    DateTime? LastRunUtc);

internal static partial class TaskSchedulerComService
{
    private const int TaskEnumHidden = 1;

    // Scheduler HRESULTs for an actual absent task/folder. Access-denied or
    // corrupted task definitions are NOT evidence of an uninstalled task.
    internal static bool IsMissingTaskError(int hresult) =>
        hresult == unchecked((int)0x80070002) || // ERROR_FILE_NOT_FOUND
        hresult == unchecked((int)0x80070003) || // ERROR_PATH_NOT_FOUND
        hresult == unchecked((int)0x8004130F);   // SCHED_E_UNKNOWN_OBJECT

    // Access denied, malformed XML, RPC failure and COM service errors must
    // NEVER masquerade as an absent task. In particular, PowerPlanGuard
    // must not delete its script if the schedule could not be removed.
    internal static bool IsKnownAbsentTaskException(Exception error) =>
        error is System.IO.FileNotFoundException or System.IO.DirectoryNotFoundException ||
        error is COMException com && IsMissingTaskError(com.HResult);

    // Separate lookup, mutation and resource-release from live COM so the
    // absence/failure distinction is verifiable without touching Windows.
    internal static bool DeleteRegisteredTaskIfPresent(
        Func<object> lookupTask, Action deleteTask, Action<object> releaseTask,
        Func<object, bool>? authorizeTask = null)
    {
        ArgumentNullException.ThrowIfNull(lookupTask);
        ArgumentNullException.ThrowIfNull(deleteTask);
        ArgumentNullException.ThrowIfNull(releaseTask);
        object? task = null;
        try
        {
            try { task = lookupTask(); }
            catch (Exception ex) when (IsKnownAbsentTaskException(ex)) { return false; }
            if (task is null)
                throw new InvalidOperationException(
                    "Task Scheduler returned a null registered task object.");
            // Names are not ownership evidence. Power Plan guard may share
            // a name with a user-replaced task: check the ACTUAL retrieved
            // IRegisteredTask XML before any destructive COM operation.
            if (authorizeTask is not null && !authorizeTask(task))
                throw new InvalidOperationException(
                    "Naplánovaná úloha má cizí definici; její odstranění bylo zablokováno.");
            try { deleteTask(); return true; }
            catch (Exception ex) when (IsKnownAbsentTaskException(ex)) { return false; }
        }
        finally
        {
            if (task is not null) releaseTask(task);
        }
    }

    // Authenticate and run through the SAME retrieved IRegisteredTask
    // handle. A separate schtasks.exe /Run /TN would re-resolve the name
    // after the authorization read and could launch a replacement task.
    // COM itself does not promise transactional isolation from other writers.
    // All delegates can be synthetic: unit tests never connect to Scheduler.
    internal static void RunRegisteredTaskIfAuthorized(
        Func<object> lookupTask,
        Func<object, string?> readTaskXml,
        Action<string?> validateTaskXml,
        Func<object, object?> runTask,
        Action<object> releaseObject,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(lookupTask);
        ArgumentNullException.ThrowIfNull(readTaskXml);
        ArgumentNullException.ThrowIfNull(validateTaskXml);
        ArgumentNullException.ThrowIfNull(runTask);
        ArgumentNullException.ThrowIfNull(releaseObject);
        token.ThrowIfCancellationRequested();
        object? task = null;
        object? running = null;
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

    // This direct COM Run() uses the same task RCW for XML admission and
    // launch. Missing/unreadable tasks and ACL failures propagate fail-closed.
    public static void RunAuthorizedTask(
        string path, Action<string?> validateTaskXml, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(validateTaskXml);
        token.ThrowIfCancellationRequested();
        using var session = TaskComSession.Open(path, out dynamic folder);
        RunRegisteredTaskIfAuthorized(
            () => (object)folder.GetTask(session.TaskName),
            registered => ((dynamic)registered).Xml?.ToString(),
            validateTaskXml,
            registered => (object?)((dynamic)registered).Run(null),
            Release,
            token);
    }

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
        // Real COM HRESULT classification is separately tested with
        // synthetic COMException objects in CoreTests, not in Release code.
        return !IsMissingTaskError(unchecked((int)0x80070005)) &&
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
            if (row.status != 0 && !IsMissingTaskError(row.status)) return false;
        }
        for (int index = 0; index < batch.Count; index++)
        {
            (int status, bool enabled, bool running, double next, double last) = batch[index];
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
            var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: false)
                ?? throw new PlatformNotSupportedException("Task Scheduler COM není dostupný.");
            serviceObj = Activator.CreateInstance(type)
                ?? throw new InvalidOperationException("Task Scheduler COM nelze vytvořit.");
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

    public static DateTime? TryGetNextRunTimeUtc(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TryNativeRuntimeState(path, out TaskRuntimeState native)) return native.NextRunUtc;
        using var session = TaskComSession.Open(path, out dynamic folder);
        object? taskObj = null;
        try
        {
            taskObj = folder.GetTask(session.TaskName);
            dynamic task = taskObj;
            DateTime next = task.NextRunTime;
            return next <= DateTime.MinValue.AddDays(1) ? null : next.ToUniversalTime();
        }
        catch
        {
            return null;
        }
        finally { Release(taskObj); }
    }
}
