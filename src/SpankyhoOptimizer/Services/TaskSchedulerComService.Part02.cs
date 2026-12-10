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
        Marshal.GetExceptionForHR(code)?.Message ?? "Task Scheduler úlohu nezměnil.";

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
                new InvalidOperationException($"Task Scheduler úlohu nezměnil (0x{code:X8}).");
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
        // The COM fallback below answers with `IsKnownAbsentTaskException`, i.e. the
        // narrow delete/authorization trio, so the native row has to be judged by the
        // same trio - the wider inventory-read set would turn a `0x80070490` into a
        // silently missing definition and let a guard script be removed.
        if (RustNativeCore.TryGetTaskXml(path, out int hresult, out string? native))
        {
            if (native is not null) return native;
            if (IsProvablyAbsentTaskError(hresult)) return null;
            throw Marshal.GetExceptionForHR(hresult) ??
                new InvalidOperationException($"Task Scheduler nevrátil definici úlohy (0x{hresult:X8}).");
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
            // Same narrow trio as the single-name path above: this batch feeds
            // `EnsureGuardTasksMayBeDeleted`, so a row may only disappear from the
            // answer when the removal itself was provably refused as "not registered".
            if (IsProvablyAbsentTaskError(row.Hresult)) continue;
            throw Marshal.GetExceptionForHR(row.Hresult) ??
                new InvalidOperationException($"Task Scheduler nevrátil definici úlohy (0x{row.Hresult:X8}).");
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


}
