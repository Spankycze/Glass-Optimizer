using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{
    // A failed native COM property setter does not prove that our task
    // state change completed. Blindly restoring the earlier snapshot can
    // overwrite an independent user/task-scheduler change. Roll back only
    // after a completed own setter AND a fresh readback still equals the
    // state we requested. Diagnostic/restore failures never mask the
    // original operation error. Synthetic delegates avoid COM in tests.
    internal static bool TryRestoreTaskStateAfterFailure(
        bool writeCompleted, bool originalEnabled, bool requestedEnabled,
        Func<bool> getCurrentEnabled, Action<bool> restoreEnabled)
    {
        ArgumentNullException.ThrowIfNull(getCurrentEnabled);
        ArgumentNullException.ThrowIfNull(restoreEnabled);
        if (!writeCompleted || originalEnabled == requestedEnabled)
            return false;
        try
        {
            if (getCurrentEnabled() != requestedEnabled)
                return false;
            restoreEnabled(originalEnabled);
            return true;
        }
        catch
        {
            // The first failure is authoritative. Never blindly retry.
            return false;
        }
    }

    // Safe synthetic regression for the real COM rollback predicate.
    // Never creates Schedule.Service or touches an installed task.
    internal static bool RunTaskRollbackOwnership188Smoke()
    {
        bool current = false;
        int reads = 0, writes = 0;
        bool Restore(bool confirmedWrite, bool original, bool requested)
        {
            return TryRestoreTaskStateAfterFailure(
                confirmedWrite, original, requested,
                () => { reads++; return current; },
                restored => { writes++; current = restored; });
        }
        // Setter threw; another task owner set the same target value.
        if (Restore(false, true, false) || reads != 0 || writes != 0)
            return false;
        // Setter succeeded, but another actor changed task state later.
        current = true;
        if (Restore(true, true, false) || reads != 1 || writes != 0)
            return false;
        // Only a confirmed own write still at our desired state can be
        // rolled back to the original after downstream failure.
        current = false;
        if (!Restore(true, true, false) || !current ||
            reads != 2 || writes != 1)
            return false;
        // A failed readback must not trigger a blind restoration write.
        int attemptedRestore = 0;
        if (TryRestoreTaskStateAfterFailure(
                true, true, false,
                () => throw new InvalidOperationException("synthetic COM read failure"),
                _ => attemptedRestore++) || attemptedRestore != 0)
            return false;
        return true;
    }

    // Verdicts the native checked-enable batch writes, in the order the core
    // documents them. Absence and refusal share one outcome here because both
    // reached the caller as the HRESULT the scheduler returned.
    private const int EnableApplied = 0;
    private const int EnableAlready = 1;
    private const int EnableUnconfirmed = 4;
    private const int EnableCancelled = 5;
    private const int EnableRollbackFailed = 6;

    // The managed read-back failure the callers were built around, kept identical
    // for the native verdict so no log line changes meaning.
    private const string EnableNotConfirmedMessage = "Task Scheduler nepotvrdil požadovaný stav.";

    // A native refusal carries only the HRESULT, so the message comes from the same
    // source the runtime used when it raised the COM exception for that code.
    private static string EnableFailureMessage(int code) =>
        (Marshal.GetExceptionForHR(code) ??
         new COMException("Task Scheduler úlohu nezměnil.", code)).Message;

    public static void SetEnabled(string path, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Final boundary: privileged callers must not bypass the same task
        // safety policy enforced by the GUI / inventory.
        TaskSchedulerService.EnsureTaskMutationAllowed(path, enabled);
        // One typed connection reads the state, skips the write when the task
        // already holds it, applies the change and reads it back on the same handle.
        // The session below still runs whenever the core is absent, older than this
        // batch or refuses to judge the name.
        IReadOnlyList<(int Index, int Verdict, int Code)>? verdicts =
            RustNativeCore.TrySetTaskEnabledBatchChecked([(path, enabled)], token);
        if (verdicts is not null)
        {
            (int index, int verdict, int code) = verdicts[0];
            if (verdict is EnableApplied or EnableAlready) return;
            if (verdict == EnableUnconfirmed)
                throw new InvalidOperationException(EnableNotConfirmedMessage);
            if (verdict == EnableCancelled) throw new OperationCanceledException();
            throw Marshal.GetExceptionForHR(code) ??
                new COMException("Task Scheduler úlohu nezměnil.", code);
        }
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

    public static string? TryGetTaskXml(string path)
    {
        // The guard and restore comparisons read this XML before anything
        // destructive, so the typed slot must give the identical definition and
        // the identical verdict split: null only for an absence the COM session
        // would have ignored, every other refusal still raised as its HRESULT.
        if (RustNativeCore.TryGetTaskXml(path, out int hresult, out string? native))
        {
            if (native is not null) return native;
            if (IsMissingTaskError(hresult)) return null;
            throw new COMException(
                "Task Scheduler nevrátil definici úlohy.", hresult);
        }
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

    /// <summary>
    /// Reads every definition over one scheduler connection instead of one
    /// handshake per name, and answers each row exactly as <see cref="TryGetTaskXml"/>
    /// would: null for an absence the COM session ignored, the scheduler HRESULT
    /// raised for any other refusal, and a name the native batch will not judge
    /// read through the single-name path. Refusal order is the caller's order, so a
    /// batch cannot let a destructive step proceed past a definition the
    /// sequential reads would have rejected.
    /// </summary>
    public static string?[] TryGetTaskXmlBatch(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return [];
        var answers = new string?[paths.Count];
        IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? batch =
            RustNativeCore.TryGetTaskXmlBatch(paths);
        for (int index = 0; index < paths.Count; index++)
        {
            if (batch is null || batch[index].NoVerdict)
            {
                answers[index] = TryGetTaskXml(paths[index]);
                continue;
            }
            (int Hresult, string? Xml, bool NoVerdict) row = batch[index];
            if (row.Xml is not null)
            {
                answers[index] = row.Xml;
                continue;
            }
            if (IsMissingTaskError(row.Hresult)) continue;
            throw new COMException(
                "Task Scheduler nevrátil definici úlohy.", row.Hresult);
        }
        return answers;
    }

    public static bool DeleteIfExists(string path, Func<string?, bool>? authorizeXml = null)
    {
        TaskComSession? session = null;
        try
        {
            session = TaskComSession.Open(path, out dynamic folder);
            return DeleteRegisteredTaskIfPresent(
                () => (object)folder.GetTask(session!.TaskName),
                () => { folder.DeleteTask(session!.TaskName, 0); },
                Release,
                authorizeXml is null ? null :
                    registered => authorizeXml(
                        ((dynamic)registered).Xml?.ToString()));
        }
        catch (Exception ex) when (IsKnownAbsentTaskException(ex)) { return false; }
        finally { session?.Dispose(); }
    }

    public static string[] SetEnabledBatch(IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Every caller, including direct privileged COM access, receives a
        // frozen validated batch. Reject contradictory duplicates before
        // changing the first task or even connecting to Schedule.Service.
        var approved = TaskSchedulerService.PrepareTaskMutationBatch(changes);
        if (approved.Length == 0) return Array.Empty<string>();
        // The native batch holds one connection for the whole list, stops at the
        // first item the scheduler refuses, reverses what it applied in reverse
        // order and answers one verdict per event, so the error list below is the
        // same text in the same order. A null answer leaves the managed loop, which
        // also reproduces an unreachable scheduler.
        IReadOnlyList<(int Index, int Verdict, int Code)>? verdicts =
            RustNativeCore.TrySetTaskEnabledBatchChecked(approved, token);
        if (verdicts is not null)
        {
            var nativeErrors = new List<string>();
            foreach ((int index, int verdict, int code) in verdicts)
            {
                if (verdict is EnableApplied or EnableAlready) continue;
                string path = approved[index].Path;
                if (verdict == EnableCancelled) throw new OperationCanceledException();
                string message = verdict == EnableUnconfirmed
                    ? EnableNotConfirmedMessage
                    : EnableFailureMessage(code);
                nativeErrors.Add(verdict == EnableRollbackFailed
                    ? "Task " + path + ": rollback selhal: " + message
                    : "Task " + path + ": " + message);
            }
            return nativeErrors.ToArray();
        }
        var errors = new List<string>();
        var changed = new List<(string Path, bool Original, bool Requested)>();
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
            foreach (var change in approved)
            {
                object? taskObj = null;
                try
                {
                    token.ThrowIfCancellationRequested();
                    int split = change.Path.LastIndexOf('\\');
                    string folderPath = split <= 0 ? "\\" : change.Path[..split];
                    string taskName = change.Path[(split + 1)..];
                    if (!folders.TryGetValue(folderPath, out var folderObj))
                    {
                        folderObj = service.GetFolder(folderPath);
                        folders[folderPath] = folderObj;
                    }
                    dynamic folder = folderObj;
                    taskObj = folder.GetTask(taskName);
                    dynamic task = taskObj;
                    bool original = task.Enabled;
                    if (original == change.Enabled) continue;
                    bool ownWriteCompleted = false;
                    try
                    {
                        task.Enabled = change.Enabled;
                        ownWriteCompleted = true;
                        if ((bool)task.Enabled != change.Enabled)
                            throw new InvalidOperationException("Task Scheduler nepotvrdil požadovaný stav.");
                        changed.Add((change.Path, original, change.Enabled));
                    }
                    catch
                    {
                        _ = TryRestoreTaskStateAfterFailure(
                            ownWriteCompleted, original, change.Enabled,
                            () => (bool)task.Enabled,
                            restore => task.Enabled = restore);
                        throw;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    errors.Add("Task " + change.Path + ": " + ex.Message);
                    break;
                }
                finally { Release(taskObj); }
            }
            if (errors.Count != 0)
            {
                for (int index = changed.Count - 1; index >= 0; index--)
                {
                    var prior = changed[index];
                    object? rollbackTaskObj = null;
                    try
                    {
                        int split = prior.Path.LastIndexOf('\\');
                        string folderPath = split <= 0 ? "\\" : prior.Path[..split];
                        string taskName = prior.Path[(split + 1)..];
                        if (!folders.TryGetValue(folderPath, out var folderObj))
                        {
                            folderObj = service.GetFolder(folderPath);
                            folders[folderPath] = folderObj;
                        }
                        dynamic folder = folderObj;
                        rollbackTaskObj = folder.GetTask(taskName);
                        dynamic task = rollbackTaskObj;
                        _ = TryRestoreTaskStateAfterFailure(
                            true, prior.Original, prior.Requested,
                            () => (bool)task.Enabled,
                            restore => task.Enabled = restore);
                    }
                    catch (Exception ex)
                    {
                        errors.Add("Task " + prior.Path + ": rollback selhal: " + ex.Message);
                    }
                    finally { Release(rollbackTaskObj); }
                }
            }
            return errors.ToArray();
        }
        finally
        {
            foreach (var folder in folders.Values) Release(folder);
            Release(serviceObj);
        }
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
            LogService.Info("tasks", $"TASK_COM_WALK_DIAG count={native.Count} enrich={includeStartupTrigger} walkMs={nativeMs:0.0} xmlReads={(includeStartupTrigger ? native.Count : 0)} xmlMs=0 source=native");
            return native.ToArray();
        }
        token.ThrowIfCancellationRequested();
        object? serviceObj = null;
        object? rootObj = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: false)
                ?? throw new PlatformNotSupportedException("Task Scheduler COM není dostupný.");
            serviceObj = Activator.CreateInstance(type)
                ?? throw new InvalidOperationException("Task Scheduler COM nelze vytvořit.");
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
            LogService.Info("tasks", $"TASK_COM_WALK_DIAG count={result.Count} enrich={includeStartupTrigger} walkMs={walkMs:0.0} xmlReads={xmlReads} xmlMs={xmlMs:0.0} source=managed");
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
