using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

internal static partial class TaskSchedulerComService
{

    private static (bool Handled, string[] Result, (string Path, bool Enabled)[] Approved) SetEnabledBatchNativePhase(IReadOnlyList<(string Path, bool Enabled)> changes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Every caller, including direct privileged COM access, receives a
        // frozen validated batch. Reject contradictory duplicates before
        // changing the first task or even connecting to Schedule.Service.
        var approved = TaskSchedulerService.PrepareTaskMutationBatch(changes);
        if (approved.Length == 0) return (true, Array.Empty<string>(), approved);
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
            return (true, nativeErrors.ToArray(), approved);
        }
        return (false, null!, approved);
    }

    private static string[] SetEnabledBatchManagedPhase((string Path, bool Enabled)[] approved, CancellationToken token)
    {
        var errors = new List<string>();
        var changed = new List<(string Path, bool Original, bool Requested)>();
        object? serviceObj = null;
        var folders = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        try
        {
            serviceObj = CreateScheduleService();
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
}

