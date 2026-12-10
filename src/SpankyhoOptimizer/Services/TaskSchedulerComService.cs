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

    // READ inventory: the five not-found statuses the scheduler really answers for an
    // unregistered folder, task or object, measured or documented in this repository
    // (`native/Spanky.NativeCore/src/tasks.rs`, `is_absence`, and the CHANGELOG entry
    // for 17.108.0, which measured `0x80070002` on `GetTask`/`DeleteTask`/`GetFolder`).
    // The batch rows carry raw scheduler HRESULTs, so a code missing here throws the
    // whole batched read back onto live COM (`TryNativeRuntimeStates`), which costs a
    // connection per name for no new information.
    // This set is deliberately WIDER than the answer a caller may act on: it may only
    // ever mean "the row stays out of the inventory". Nothing destructive reads it -
    // deletion, guard replacement and mutation authorization use
    // `IsProvablyAbsentTaskError`, because a scheduler that answers the generic
    // `ERROR_NOT_FOUND`/`SCHED_E_TASK_NOT_FOUND` can be answering about something else
    // than the task (an unreached folder, a stale collection entry) and a removal that
    // was never proven must not read as "already gone".
    internal static bool IsMissingTaskError(int hresult) =>
        hresult == unchecked((int)0x80070002) || // ERROR_FILE_NOT_FOUND - measured answer of GetTask/DeleteTask
        hresult == unchecked((int)0x80070003) || // ERROR_PATH_NOT_FOUND - the folder is not registered
        hresult == unchecked((int)0x80070490) || // ERROR_NOT_FOUND / SCHED_E_NOT_FOUND - read only
        hresult == unchecked((int)0x8004130F) || // SCHED_E_UNKNOWN_OBJECT
        hresult == unchecked((int)0x80041325);   // SCHED_E_TASK_NOT_FOUND - read only

    // DELETE / MUTATION AUTHORIZATION: the three codes this repository shipped before
    // the read set was widened, and the only ones a destructive or authorizing decision
    // may treat as "the task is provably not registered". `0x80070005` (access denied),
    // a malformed definition, an RPC or service failure - and now also the generic
    // `0x80070490`/`0x80041325` - propagate instead, so `PowerPlanGuard` keeps its
    // script when the schedule was not actually removed and a guard task whose absence
    // is not provable is never overwritten as if it were missing.
    internal static bool IsProvablyAbsentTaskError(int hresult) =>
        hresult == unchecked((int)0x80070002) || // ERROR_FILE_NOT_FOUND
        hresult == unchecked((int)0x80070003) || // ERROR_PATH_NOT_FOUND
        hresult == unchecked((int)0x8004130F);   // SCHED_E_UNKNOWN_OBJECT

    // Access denied, malformed XML, RPC failure and COM service errors must
    // NEVER masquerade as an absent task. In particular, PowerPlanGuard
    // must not delete its script if the schedule could not be removed.
    internal static bool IsKnownAbsentTaskException(Exception error) =>
        error is System.IO.FileNotFoundException or System.IO.DirectoryNotFoundException ||
        error is COMException com && IsProvablyAbsentTaskError(com.HResult);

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


}
